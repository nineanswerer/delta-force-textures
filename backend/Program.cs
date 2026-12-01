using System.Security.Cryptography;
using System.Text.Json;
using CUE4Parse.Encryption.Aes;
using CUE4Parse.FileProvider;
using CUE4Parse.MappingsProvider;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Versions;
using CUE4Parse_Conversion.Textures;
using SkiaSharp;

namespace DeltaForceExtractor;

internal sealed record AesKeyEntry(string Guid, string Key);

internal sealed record ExtractorConfig(
    string PakDirectory,
    string OutputDirectory,
    string BuildVersion,
    string EGameOverride,
    string? UsmapPath,
    string? PreviousManifestPath,
    List<AesKeyEntry> AesKeys,
    List<string> IncludePrefixes,
    int MaxExportCount = 0
);

internal sealed record TextureManifestItem(
    string id,
    string name,
    string zhName,
    string category,
    int resolution,
    string channel,
    string format,
    string pak,
    string path,
    string build,
    bool isNew,
    string hash,
    string file
);

internal sealed class Program
{
    private static int Main(string[] args)
    {
        var configPath = args.Length > 0 ? args[0] : "config.json";
        if (!File.Exists(configPath))
        {
            Console.Error.WriteLine($"[Error] 配置文件不存在: {Path.GetFullPath(configPath)}");
            return 1;
        }

        var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var config = JsonSerializer.Deserialize<ExtractorConfig>(File.ReadAllText(configPath), jsonOpts);
        if (config is null || !Directory.Exists(config.PakDirectory))
        {
            Console.Error.WriteLine("[Error] 配置无效或 PakDirectory 目录不存在。");
            return 1;
        }

        if (!Enum.TryParse<EGame>(config.EGameOverride, ignoreCase: true, out var eGame))
        {
            Console.WriteLine($"[Warn] 未识别的 EGame '{config.EGameOverride}'，回退至 GAME_UE4_27。");
            eGame = EGame.GAME_UE4_27;
        }

        var prevHashes = LoadPreviousHashes(config.PreviousManifestPath);
        Directory.CreateDirectory(config.OutputDirectory);
        var texturesOutDir = Path.Combine(config.OutputDirectory, "textures");
        Directory.CreateDirectory(texturesOutDir);

        Console.WriteLine($"[Init] 扫描目录: {config.PakDirectory} (EGame={eGame})");
        using var provider = new DefaultFileProvider(
            config.PakDirectory,
            SearchOption.AllDirectories,
            isCaseInsensitive: true,
            new VersionContainer(eGame)
        );

        provider.Initialize();

        if (!string.IsNullOrWhiteSpace(config.UsmapPath) && File.Exists(config.UsmapPath))
        {
            provider.MappingsContainer = new FileUsmapTypeMappingsProvider(config.UsmapPath);
            Console.WriteLine($"[Mappings] 已加载 .usmap: {config.UsmapPath}");
        }

        // 注入多把 AES 密钥（三角洲行动等大型 UE 项目通常使用多把密钥）
        var keysToSubmit = new Dictionary<FGuid, FAesKey>();
        foreach (var entry in config.AesKeys)
        {
            var guid = string.IsNullOrWhiteSpace(entry.Guid) ? new FGuid() : new FGuid(entry.Guid);
            keysToSubmit[guid] = new FAesKey(entry.Key);
        }
        provider.SubmitKeys(keysToSubmit);
        Console.WriteLine($"[Keys] 已提交 {keysToSubmit.Count} 把 AES 密钥，挂载文件数: {provider.Files.Count}");

        var manifestItems = new List<TextureManifestItem>();
        var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var exportedCount = 0;

        foreach (var kvp in provider.Files)
        {
            var vPath = kvp.Key;
            if (!vPath.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
                continue;

            if (config.IncludePrefixes.Count > 0 &&
                !config.IncludePrefixes.Any(p => vPath.Contains(p, StringComparison.OrdinalIgnoreCase)))
                continue;

            var pkgPath = vPath[..^".uasset".Length];
            IReadOnlyList<CUE4Parse.UE4.Assets.Exports.UObject> objects;
            try
            {
                objects = provider.LoadAllObjects(pkgPath);
            }
            catch
            {
                continue;
            }

            foreach (var obj in objects)
            {
                if (obj is not UTexture2D texture)
                    continue;

                SKBitmap? bitmap = null;
                try
                {
                    bitmap = texture.Decode(ETexturePlatform.DesktopMobile);
                }
                catch
                {
                    continue;
                }

                if (bitmap is null)
                    continue;

                using (bitmap)
                using (var image = SKImage.FromBitmap(bitmap))
                using (var encoded = image.Encode(SKEncodedImageFormat.Webp, 92))
                {
                    if (encoded is null) continue;
                    var bytes = encoded.ToArray();
                    var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    var relFile = $"{sha256[..2]}/{sha256}.webp";
                    var absFile = Path.Combine(texturesOutDir, relFile);

                    if (seenHashes.Add(sha256) && !File.Exists(absFile))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(absFile)!);
                        File.WriteAllBytes(absFile, bytes);
                    }

                    var texName = texture.Name;
                    var channel = InferChannel(texName);
                    var category = InferCategory(vPath);
                    var isNew = prevHashes.Count == 0 || !prevHashes.Contains(sha256);

                    manifestItems.Add(new TextureManifestItem(
                        id: $"df-{sha256[..10]}",
                        name: texName,
                        zhName: texName,
                        category: category,
                        resolution: Math.Max(bitmap.Width, bitmap.Height),
                        channel: channel,
                        format: $"{texture.Format} ({(texture.SRGB ? "sRGB" : "Linear")})",
                        pak: kvp.Value.Vfs?.Name ?? "unknown.ucas",
                        path: "/" + pkgPath,
                        build: config.BuildVersion,
                        isNew: isNew,
                        hash: sha256[..32],
                        file: $"textures/{relFile}"
                    ));

                    exportedCount++;
                    if (config.MaxExportCount > 0 && exportedCount >= config.MaxExportCount)
                        goto Done;
                }
            }
        }

    Done:
        var outputManifest = new
        {
            game = "Delta Force",
            appId = 2507950,
            build = config.BuildVersion,
            generatedAt = DateTimeOffset.UtcNow.ToString("O"),
            count = manifestItems.Count,
            assets = manifestItems
        };

        var manifestPath = Path.Combine(config.OutputDirectory, "manifest.json");
        File.WriteAllText(
            manifestPath,
            JsonSerializer.Serialize(outputManifest, new JsonSerializerOptions { WriteIndented = true })
        );

        Console.WriteLine($"[Done] 成功导出 {manifestItems.Count} 张贴图，清单已写入: {manifestPath}");
        return 0;
    }

    private static HashSet<string> LoadPreviousHashes(string? prevPath)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(prevPath) || !File.Exists(prevPath))
            return set;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(prevPath));
            if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in assets.EnumerateArray())
                {
                    if (item.TryGetProperty("hash", out var h) && h.GetString() is string s)
                        set.Add(s);
                }
            }
        }
        catch
        {
            // 忽略损坏的旧清单，视为全量新增
        }
        return set;
    }

    private static string InferChannel(string name)
    {
        if (name.EndsWith("_N", StringComparison.OrdinalIgnoreCase) || name.Contains("Normal", StringComparison.OrdinalIgnoreCase))
            return "Normal";
        if (name.EndsWith("_ORM", StringComparison.OrdinalIgnoreCase) || name.Contains("_MRO", StringComparison.OrdinalIgnoreCase))
            return "ORM";
        if (name.StartsWith("T_UI_", StringComparison.OrdinalIgnoreCase) || name.Contains("/UI/", StringComparison.OrdinalIgnoreCase))
            return "UI Sprite";
        return "Albedo";
    }

    private static string InferCategory(string vPath)
    {
        if (vPath.Contains("/Weapons/", StringComparison.OrdinalIgnoreCase)) return "武器涂装";
        if (vPath.Contains("/Characters/", StringComparison.OrdinalIgnoreCase) || vPath.Contains("/Operators/", StringComparison.OrdinalIgnoreCase)) return "干员装备";
        if (vPath.Contains("/UI/", StringComparison.OrdinalIgnoreCase)) return "UI 图标";
        return "战场环境";
    }
}
