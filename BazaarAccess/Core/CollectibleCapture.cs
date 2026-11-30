using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BazaarGameShared;
using BepInEx;
using TheBazaar;
using TheBazaar.AppFramework;
using TheBazaar.Assets.Scripts.ScriptableObjectsScripts;
using UnityEngine;

namespace BazaarAccess.Core;

/// <summary>
/// Test mode only (command "capture &lt;collection type | All&gt; [max]"): saves the pictures the game draws for its
/// cosmetics, every one in the game's data, owned or not, so their looks can be described by hand. Writes PNGs and an
/// index per type to BepInEx/BazaarAccess-captures/&lt;type&gt;. A cosmetic already captured is skipped, so a run after a
/// game update only fetches the new ones. Research material: it stays on the machine and never ships with the mod.
/// </summary>
public static class CollectibleCapture
{
    private static readonly string Root = Path.Combine(Paths.BepInExRootPath, "BazaarAccess-captures");

    // Transparent areas keep whatever colour the artist left in them, which some viewers show as stray blocks:
    // every picture is laid over this flat grey instead.
    private static readonly Color32 Background = new Color32(128, 128, 128, 255);

    public static async void Run(string typeArg, int max)
    {
        try
        {
            var manager = Services.Get<CollectionManager>();
            if (manager == null)
            {
                Plugin.Logger.LogWarning("CAPTURE: no CollectionManager");
                return;
            }

            bool all = string.Equals(typeArg, "All", StringComparison.OrdinalIgnoreCase);
            var wanted = all ? (BazaarInventoryTypes.ECollectionType?)null
                : (BazaarInventoryTypes.ECollectionType)Enum.Parse(typeof(BazaarInventoryTypes.ECollectionType), typeArg, true);

            var byType = Data.GetStatic().GetCollectibleMap().Values
                .Select(c => new { Data = c, Type = AssetDataHelper.GetCollectionByType(c.Type) })
                .Where(c => wanted == null || c.Type == wanted.Value)
                .GroupBy(c => c.Type);

            foreach (var group in byType)
            {
                string folder = Path.Combine(Root, group.Key.ToString());
                Directory.CreateDirectory(folder);
                var index = new List<string> { "id\tname\trarity\tseason\thero\towned\tfiles" };
                int captured = 0;

                foreach (var entry in group.OrderBy(c => c.Data.HeroId).ThenBy(c => c.Data.Name))
                {
                    var c = entry.Data;
                    string id = c.Id.ToString("N");
                    var files = new List<string>();

                    bool already = Directory.GetFiles(folder, id + "_*.png").Length > 0;
                    if (already)
                    {
                        files.AddRange(Directory.GetFiles(folder, id + "_*.png").Select(Path.GetFileName));
                    }
                    else if (captured < max)
                    {
                        captured++;
                        await CaptureOne(manager, id, folder, files);
                    }
                    else
                    {
                        files.Add("(not captured: over the limit)");
                    }

                    string name = Clean(string.IsNullOrEmpty(c.Name) ? c.InternalName : c.Name);
                    index.Add(string.Join("\t", id, name, c.Rarity, c.SeasonId, c.HeroId,
                        manager.HasCollectibleOfThisTypeInCollection(id) ? "yes" : "no", string.Join(" ", files)));
                }

                File.WriteAllLines(Path.Combine(folder, "index.tsv"), index);
                Plugin.Logger.LogInfo($"CAPTURE {group.Key}: {group.Count()} in the game, {captured} newly captured");
            }

            Plugin.Logger.LogInfo($"CAPTURE done: {Root}");
            TolkWrapper.Speak("Capture done"); // what the capture scripts wait for (test runs are muted)
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"CAPTURE failed: {ex}");
            TolkWrapper.Speak("Capture failed");
        }
    }

    private static async Task CaptureOne(CollectionManager manager, string id, string folder, List<string> files)
    {
        try
        {
            var asset = await manager.GetCollectibleAssetDataSO(id, CancellationToken.None);
            if (asset == null)
            {
                files.Add("(no asset)");
                return;
            }

            var saved = new HashSet<Texture>();
            if (asset is SkinAssetDataSO skin)
                await Try(() => skin.LoadStoreImageAsync(), folder, id, "store", files, saved);

            // Each loader on its own: some types leave one unimplemented (a stash's store picture, every card skin's).
            await Try(() => asset.LoadPortrait(false), folder, id, "portrait", files, saved);
            await Try(() => asset.LoadMarketplaceDetailsAssetAsync(), folder, id, "store", files, saved);
            await Try(() => asset.LoadCollectionDetailsAssetAsync(), folder, id, "details", files, saved);

            if (!files.Any(f => f.EndsWith(".png"))) files.Add("(no picture: 3D or sound only)");
        }
        catch (Exception ex)
        {
            // An id with no addressable location is a cosmetic not shipped in this build.
            files.Add(ex is UnityEngine.AddressableAssets.InvalidKeyException ? "(not in this build)" : "error: " + Clean(ex.Message));
        }
    }

    private static async Task Try<T>(Func<Task<T>> load, string folder, string id, string kind, List<string> files,
        HashSet<Texture> saved) where T : UnityEngine.Object
    {
        try
        {
            Save(await load(), folder, id, kind, files, saved);
        }
        catch (NotImplementedException)
        {
            // This type has no such picture.
        }
        catch (Exception ex)
        {
            files.Add($"{kind} error: " + Clean(ex.Message));
        }
    }

    private static string Clean(string text) => TextHelper.CleanText(text ?? "").Replace('\t', ' ');

    // Saves a texture or a sprite (a sprite is its rectangle of its texture). Anything else (a 3D prefab, a sound) and a
    // texture already saved under another name are skipped.
    private static void Save(UnityEngine.Object picture, string folder, string id, string kind, List<string> files,
        HashSet<Texture> saved)
    {
        Texture2D texture;
        Rect rect;
        switch (picture)
        {
            case Texture2D t:
                texture = t;
                rect = new Rect(0, 0, t.width, t.height);
                break;
            case Sprite s when s.texture != null:
                texture = s.texture;
                rect = s.textureRect;
                break;
            default:
                return;
        }
        if (!saved.Add(texture)) return;

        string name = $"{id}_{kind}.png";
        if (files.Contains(name)) name = $"{id}_{kind}{files.Count}.png";

        // Bundle textures are not CPU-readable: draw into a render texture and read that back.
        var rt = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
        var previous = RenderTexture.active;
        try
        {
            Graphics.Blit(texture, rt);
            RenderTexture.active = rt;
            int w = (int)rect.width, h = (int)rect.height;
            var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(rect.x, rect.y, w, h), 0, 0);
            copy.Apply();

            var pixels = copy.GetPixels32();
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = Color32.Lerp(Background, new Color32(pixels[i].r, pixels[i].g, pixels[i].b, 255), pixels[i].a / 255f);
            copy.SetPixels32(pixels);
            copy.Apply();

            File.WriteAllBytes(Path.Combine(folder, name), copy.EncodeToPNG());
            UnityEngine.Object.Destroy(copy);
            files.Add(name);
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
        }
    }
}
