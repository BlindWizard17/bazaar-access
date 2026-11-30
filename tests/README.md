# Speech regression tests

Each test plays a short scripted piece of The Bazaar and records everything the
mod says. That record is compared with a **golden copy**, a transcript someone
has listened to and confirmed. A feature is checked by ear once; after that, the
runner notices if anything it says ever changes.

The game must be closed first. The runner starts it through Steam with the mod
in test mode, silent (speech is logged, not spoken), and closes it when done.
It puts your settings back afterwards. Tests play on your real account, so a
scenario should only read menus: never buy, sell, open chests or start a run.

## Commands

```
python tools/runtests.py                 run every test
python tools/runtests.py profile         run one test
python tools/runtests.py --list          which tests have a golden copy
python tools/runtests.py --listen NAME   play a test ALOUD, slower, to check it by ear
python tools/runtests.py --accept NAME   make the last run the golden copy
```

Results, one per test:

- **PASS**: said exactly what the golden copy says.
- **FAIL**: said something different. Lines marked `missing:` were in the golden
  copy and are gone; lines marked `new:` are what it says now.
- **NEW**: no golden copy yet. Read `tests/out/NAME.txt` or use `--listen`, then `--accept` it.
- **ERROR**: the test could not finish (the game didn't start, an expected line
  never came). What was said up to then is still in `tests/out/NAME.txt`.

## Writing a test

A test is a text file in `tests/scenarios`, one step per line:

```
waitfor "Main Menu" 180    wait until a line matching this is spoken (seconds, default 60)
key Down                   press one of the mod's keys (AccessibleKey names: Up Down Left
                           Right Confirm Back Home End Tab...)
key Down*5                 ...five times
realkey Confirm            press the real key, so the game sees it too, not only the mod
                           (Confirm Back Up Down Left Right): for bugs where the game's own
                           handling of a key gets in the way
search "Profile" Down 40   press Down until a line matching "Profile" is said (at most 40)
readall Down               press Down until the list ends (a line repeats or the first
                           comes round again): reads a whole panel
wait 4                     let 4 seconds pass
note opening the profile   a marker in the transcript, to make it readable
numbers any                every number is written as # in this test (stats that change as you play)
record off / record on      leave the steps between out of the transcript (getting somewhere
                           through a menu that changes with the game's state)
mod where                  any other test-mode command, as is (nav, click, escape, where)
```

Lines starting with `#` are comments. Patterns are regular expressions; put
them in double quotes when they have spaces.

Speech before the first `waitfor` (loading, login, news) changes from day to day,
so the transcript starts at the line that first `waitfor` matched.

## Files

- `scenarios/`: the tests
- `golden/`: confirmed transcripts
- `out/`: the latest run (not kept in git)
