"""Speech regression tests: play scripted scenarios in the real game, compare what the mod said.

Each scenario in tests/scenarios is played in The Bazaar with the mod in test mode,
silently, and everything the mod says lands in tests/out. It is compared line by
line with the copy in tests/golden, a transcript someone listened to and confirmed.

    python tools/runtests.py                  run every scenario
    python tools/runtests.py profile          run one (or several) by name
    python tools/runtests.py --list           list scenarios and their state
    python tools/runtests.py --listen NAME    play NAME aloud through the screen
                                              reader, slower, to check it by ear
    python tools/runtests.py --accept NAME    make NAME's latest output the golden
                                              copy (only after checking it)

The game must be CLOSED first. The runner starts it through Steam, drives the mod
through its test mode (BepInEx/BazaarAccess-commands.txt), reads the speech from
BepInEx/LogOutput.log and closes the game afterwards. It plays on your real
account, so scenarios should only read menus, never buy, sell or start a run.
"""
import argparse
import csv
import difflib
import os
import re
import shutil
import subprocess
import sys
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TESTS = os.path.join(ROOT, "tests")
SCENARIOS = os.path.join(TESTS, "scenarios")
GOLDEN = os.path.join(TESTS, "golden")
OUT = os.path.join(TESTS, "out")

DEFAULT_GAME = r"C:\Program Files (x86)\Steam\steamapps\common\The Bazaar"
STEAM_URL = "steam://rungameid/1617400"
GAME_PROCESS = "TheBazaar.exe"

# How long to let the mod answer a key before the next step (seconds).
SETTLE = 0.6
# With --listen, long enough for most lines to be heard before the next key.
LISTEN_SETTLE = 2.5
# The mod polls its command file four times a second; a command it has not echoed by now was lost.
ECHO_TIMEOUT = 10
STARTUP_TIMEOUT = 240

SPEECH_RE = re.compile(r"\] SPEECH: (.*?)(?:   <= .*)?$")
ECHO_RE = re.compile(r"\] TEST> (.*)$")
NUMBER_RE = re.compile(r"\d[\d.,:]*[KMBkmb]?\b")


class ScenarioError(Exception):
    pass


class Game:
    """One test run of the game: config switched to test mode, launched, log followed."""

    def __init__(self, game_dir, listen):
        self.bepinex = os.path.join(game_dir, "BepInEx")
        self.log_path = os.path.join(self.bepinex, "LogOutput.log")
        self.commands = os.path.join(self.bepinex, "BazaarAccess-commands.txt")
        self.mute = os.path.join(self.bepinex, "BazaarAccess-mute.txt")
        self.config = os.path.join(self.bepinex, "config", "BazaarAccess.cfg")
        self.listen = listen
        self._config_backup = None
        self._offset = 0
        self._partial = ""
        self._unread = []  # lines read from the file but not yet handed out

    # --- setup and teardown ---

    def start(self):
        if is_running():
            raise ScenarioError("The Bazaar is running. Close it first; the runner starts its own.")
        if not os.path.exists(self.config):
            raise ScenarioError(f"no mod config at {self.config}; start the game with the mod once first")
        with open(self.config, encoding="utf-8") as f:
            self._config_backup = f.read()
        test_config, n = re.subn(r"(?m)^TestMode = \w+", "TestMode = true", self._config_backup)
        if n == 0:
            raise ScenarioError("BazaarAccess.cfg has no TestMode line; this mod build has no test mode")
        with open(self.config, "w", encoding="utf-8") as f:
            f.write(test_config)
        remove(self.commands)
        if self.listen:
            remove(self.mute)
        else:
            with open(self.mute, "w") as f:
                f.write("Created by tools/runtests.py: the mod logs speech without saying it.\n")

        launched = time.time()
        os.startfile(STEAM_URL)
        # BepInEx starts a fresh log each launch; wait for it, then for the mod to load.
        deadline = launched + STARTUP_TIMEOUT
        while not (os.path.exists(self.log_path) and os.path.getmtime(self.log_path) >= launched - 1):
            if time.time() > deadline:
                raise ScenarioError("the game did not start (no new BepInEx log)")
            time.sleep(0.5)
        self.wait_log(lambda line: "BazaarAccess loaded" in line or "Harmony patches applied" in line,
                      deadline - time.time(), "the mod to load")

    def stop(self):
        try:
            if is_running():
                self.send("quit", echo=False)
                deadline = time.time() + 30
                while is_running() and time.time() < deadline:
                    time.sleep(0.5)
                if is_running():
                    subprocess.run(["taskkill", "/IM", GAME_PROCESS, "/F"], capture_output=True)
        finally:
            remove(self.commands)
            remove(self.mute)
            if self._config_backup is not None:
                with open(self.config, "w", encoding="utf-8") as f:
                    f.write(self._config_backup)

    # --- the log ---

    def read_new_lines(self):
        """Complete lines added to the log since the last call."""
        if self._unread:
            lines, self._unread = self._unread, []
            return lines
        try:
            size = os.path.getsize(self.log_path)
            if size < self._offset:  # a new log replaced the old one
                self._offset, self._partial = 0, ""
            with open(self.log_path, "rb") as f:
                f.seek(self._offset)
                data = f.read()
            self._offset += len(data)
        except OSError:
            return []
        text = self._partial + data.decode("utf-8", errors="replace")
        lines = text.split("\n")
        self._partial = lines.pop()
        return [line.rstrip("\r") for line in lines]

    def wait_log(self, predicate, timeout, what, on_line=None):
        deadline = time.time() + max(timeout, 0)
        while True:
            lines = self.read_new_lines()
            for i, line in enumerate(lines):
                if on_line:
                    on_line(line)
                if predicate(line):
                    self._unread = lines[i + 1:] + self._unread  # the rest belongs to the next step
                    return line
            if time.time() > deadline:
                raise ScenarioError(f"timed out waiting for {what}")
            if not is_running():
                raise ScenarioError(f"the game closed while waiting for {what}")
            time.sleep(0.1)

    # --- commands ---

    def send(self, command, echo=True, on_line=None):
        tmp = self.commands + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            f.write(command + "\n")
        os.replace(tmp, self.commands)  # the mod must never read a half-written file
        if echo:
            self.wait_log(lambda line: (m := ECHO_RE.search(line)) is not None and m.group(1) == command,
                          ECHO_TIMEOUT, f"the mod to run '{command}'", on_line)


class Run:
    """Plays one scenario and builds its transcript."""

    def __init__(self, game, settle):
        self.game = game
        self.settle = settle
        self.transcript = []
        self.recording = False  # speech before the first 'waitfor' (login, news) varies, so it is left out
        self.paused = False  # 'record off': the steps still run, but nothing goes into the transcript
        self.numbers_any = False
        self.heard = []  # what the last key press made the mod say, recorded or not
        self._last_said = None
        self.since_step = []  # everything said since the last key or command step, recorded or not

    def on_line(self, line):
        m = SPEECH_RE.search(line)
        if m and self.recording:
            self.heard.append(self.mask(m.group(1).strip()))
            self.since_step.append(m.group(1).strip())
            self._last_said = self.heard[-1]
        if m and self.recording and not self.paused:
            self.transcript.append("SAY " + self.mask(m.group(1).strip()))

    def mask(self, text):
        return NUMBER_RE.sub("#", text) if self.numbers_any else text

    def step(self, text):
        self.since_step = []
        if not self.paused:
            self.transcript.append("--- " + text)

    def pump(self, seconds):
        deadline = time.time() + seconds
        while time.time() < deadline:
            for line in self.game.read_new_lines():
                self.on_line(line)
            time.sleep(0.1)

    def last_said(self):
        return self._last_said

    def press(self, key):
        self.heard = []
        self.game.send("key " + key, on_line=self.on_line)
        self.pump(self.settle)
        return self.heard

    def play(self, path):
        with open(path, encoding="utf-8") as f:
            lines = f.read().splitlines()
        for number, raw in enumerate(lines, 1):
            line = raw.strip()
            if not line or line.startswith("#"):
                continue
            try:
                self.run_step(line)
            except ScenarioError as e:
                raise ScenarioError(f"line {number} ({line}): {e}")

    def run_step(self, line):
        parts = split_args(line)
        verb, args = parts[0].lower(), parts[1:]

        if verb == "record":
            self.paused = args != ["on"]
            self._last_said = None
        elif verb == "numbers":
            self.numbers_any = args == ["any"]
        elif verb == "note":
            self.step("note " + " ".join(args))
        elif verb == "wait":
            self.pump(float(args[0]))
        elif verb == "waitfor":
            pattern = re.compile(args[0])
            timeout = float(args[1]) if len(args) > 1 else 60
            # A line already said since the last step counts too.
            if any(pattern.search(said) for said in self.since_step):
                return
            def matched(log_line):
                m = SPEECH_RE.search(log_line)
                return m is not None and pattern.search(m.group(1)) is not None
            first = not self.recording
            self.recording = True
            if first:
                # Record from the line that matches, not the startup speech before it.
                hit = self.game.wait_log(matched, timeout, f"speech matching {args[0]}")
                self.on_line(hit)
            else:
                self.game.wait_log(matched, timeout, f"speech matching {args[0]}", self.on_line)
            self.pump(self.settle)
        elif verb == "key":
            key, times = (args[0].split("*") + ["1"])[:2]
            for _ in range(int(times)):
                self.step("key " + key)
                self.press(key)
        elif verb == "realkey":
            # A physical key press the game sees too (its own submit and navigation), not only the mod.
            key, times = (args[0].split("*") + ["1"])[:2]
            for _ in range(int(times)):
                self.step("realkey " + key)
                self.game.send("realkey " + key, on_line=self.on_line)
                self.pump(self.settle)
        elif verb == "search":
            pattern = re.compile(args[0])
            key = args[1]
            times = int(args[2]) if len(args) > 2 else 30
            for _ in range(times):
                self.step("key " + key)
                if any(pattern.search(said) for said in self.press(key)):
                    return
            raise ScenarioError(f"{key} pressed {times} times without hearing {args[0]}")
        elif verb == "readall":
            # Press until a line repeats (the end of a list) or the first line comes round again.
            key = args[0]
            limit = int(args[1]) if len(args) > 1 else 100
            first, previous = None, self.last_said()
            for _ in range(limit):
                self.step("key " + key)
                said = self.press(key)
                current = said[-1] if said else previous
                if current == previous or (first is not None and current == first):
                    return
                first = first if first is not None else current
                previous = current
            raise ScenarioError(f"{key} pressed {limit} times and the list never ended")
        elif verb == "mod":
            command = " ".join(args)
            self.step(command)
            self.game.send(command, on_line=self.on_line)
            self.pump(self.settle)
        else:
            raise ScenarioError(f"unknown step '{verb}'")


def split_args(line):
    """Words, with "double quoted" phrases kept whole (for regular expressions with spaces)."""
    return [a if a else b for a, b in re.findall(r'"([^"]*)"|(\S+)', line)]


def is_running():
    # A game that crashed can leave a process behind that Windows won't end, using under a megabyte; only a process
    # with real memory in use (a running game uses gigabytes) counts.
    out = subprocess.run(["tasklist", "/FI", f"IMAGENAME eq {GAME_PROCESS}", "/NH", "/FO", "CSV"],
                         capture_output=True, text=True).stdout
    for row in csv.reader(out.splitlines()):
        if len(row) >= 5 and row[0].lower() == GAME_PROCESS.lower():
            kb = int(re.sub(r"\D", "", row[4]) or 0)
            if kb > 50_000:
                return True
    return False


def remove(path):
    try:
        os.remove(path)
    except FileNotFoundError:
        pass


def scenario_names():
    return sorted(f[:-4] for f in os.listdir(SCENARIOS) if f.endswith(".txt"))


def compare(name):
    out_path = os.path.join(OUT, name + ".txt")
    golden_path = os.path.join(GOLDEN, name + ".txt")
    with open(out_path, encoding="utf-8") as f:
        got = f.read().splitlines()
    if not os.path.exists(golden_path):
        return "NEW", []
    with open(golden_path, encoding="utf-8") as f:
        want = f.read().splitlines()
    if got == want:
        return "PASS", []
    report = []
    for line in difflib.ndiff(want, got):
        if line.startswith("- "):
            report.append("  missing: " + line[2:])
        elif line.startswith("+ "):
            report.append("  new:     " + line[2:])
    return "FAIL", report


def run_one(name, args):
    # A path to a script elsewhere (a research script such as tools/capture/*.txt) runs too, outside "run every test".
    path = name if name.endswith(".txt") else os.path.join(SCENARIOS, name + ".txt")
    name = os.path.splitext(os.path.basename(name))[0]
    if not os.path.exists(path):
        print(f"{name}: ERROR, no scenario tests/scenarios/{name}.txt")
        return False
    game = Game(args.game, args.listen)
    run = Run(game, LISTEN_SETTLE if args.listen else SETTLE)
    error = None
    try:
        game.start()
        run.play(path)
    except ScenarioError as e:
        error = str(e)
    finally:
        game.stop()

    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(OUT, name + ".txt"), "w", encoding="utf-8") as f:
        f.write("\n".join(run.transcript) + "\n")
    if error:
        print(f"{name}: ERROR, {error}")
        print(f"  what was said so far is in tests/out/{name}.txt")
        return False
    result, report = compare(name)
    print(f"{name}: {result}")
    for line in report:
        print(line)
    if result == "NEW":
        print(f"  no golden copy yet: read tests/out/{name}.txt or listen with --listen {name},")
        print(f"  then --accept {name}")
    return result == "PASS"


def main():
    parser = argparse.ArgumentParser(description="Bazaar Access speech regression tests")
    parser.add_argument("names", nargs="*", help="scenarios to run (default: all)")
    parser.add_argument("--list", action="store_true", help="list scenarios and whether each has a golden copy")
    parser.add_argument("--accept", metavar="NAME", help="make NAME's latest output its golden copy")
    parser.add_argument("--listen", metavar="NAME", help="play NAME aloud at a listening pace")
    parser.add_argument("--game", default=os.environ.get("BAZAAR_DIR", DEFAULT_GAME),
                        help="the game's folder (or set BAZAAR_DIR)")
    args = parser.parse_args()

    if args.list:
        for name in scenario_names():
            state = "golden" if os.path.exists(os.path.join(GOLDEN, name + ".txt")) else "no golden copy"
            print(f"{name}: {state}")
        return 0
    if args.accept:
        src = os.path.join(OUT, args.accept + ".txt")
        if not os.path.exists(src):
            print(f"no output for {args.accept}; run it first")
            return 1
        os.makedirs(GOLDEN, exist_ok=True)
        shutil.copyfile(src, os.path.join(GOLDEN, args.accept + ".txt"))
        print(f"{args.accept}: golden copy updated")
        return 0

    if args.listen:
        names = [args.listen]
        args.listen = True
    else:
        names = args.names or scenario_names()
        args.listen = False
    results = [run_one(name, args) for name in names]
    return 0 if all(results) else 1


if __name__ == "__main__":
    sys.exit(main())
