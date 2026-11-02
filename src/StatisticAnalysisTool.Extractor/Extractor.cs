using StatisticAnalysisTool.Extractor.Enums;

namespace StatisticAnalysisTool.Extractor;

public class Extractor
{
    private readonly LocalizationData _localizationData = new();
    private readonly string _mainGameServerFolderString;

    public Extractor(string mainGameFolder, ServerType serverType)
    {
        _mainGameServerFolderString =
            ResolveMainGameServerFolder(mainGameFolder, serverType);
    }

    private async Task LoadLocationDataAsync()
    {
        if (_localizationData.IsDataLoaded())
        {
            return;
        }

        await _localizationData.LoadDataAsync(_mainGameServerFolderString);
    }

    public Dictionary<string, Dictionary<string, string>> GameLocalization => _localizationData.AllLocalized;

    public async Task ExtractIndexedItemGameDataAsync(string outputDirPath, string indexedItemsFileName)
    {
        await LoadLocationDataAsync();
        await ItemData.CreateItemDataAsync(_mainGameServerFolderString, _localizationData, outputDirPath, indexedItemsFileName);
    }

    public async Task ExtractGameDataAsync(string outputDirPath, string[] binFileNamesToExtract)
    {
        await LoadLocationDataAsync();
        await BinaryDumper.ExtractAsJsonAsync(_mainGameServerFolderString, outputDirPath, binFileNamesToExtract);
    }

    public async Task ExtractGameDataFromXmlAsync(string outputDirPath, string[] binFileNamesToExtract)
    {
        await LoadLocationDataAsync();
        await BinaryDumper.ExtractAsXmlAsync(_mainGameServerFolderString, outputDirPath, binFileNamesToExtract);
    }

    private static string GetServerTypeString(ServerType serverType)
    {
        string serverTypeString = serverType switch
        {
            ServerType.Staging => "staging",
            ServerType.Playground => "playground",
            _ => "game"
        };

        return serverTypeString;
    }

    public static bool IsBinFileNewer(string toolFilePath, string mainGameFolder, ServerType serverType, string binFileName)
    {
        try
        {
            var binFilePath = GetGameDataFilePath(
                mainGameFolder,
                serverType,
                $"{binFileName}.bin");

            if (!File.Exists(binFilePath))
            {
                return false;
            }

            if (!File.Exists(toolFilePath))
            {
                return true;
            }

            try
            {
                var toolFileDateTime = File.GetLastWriteTime(toolFilePath);
                if (File.GetLastWriteTime(binFilePath) > toolFileDateTime)
                {
                    return true;
                }
            }
            catch
            {
                return false;
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsValidMainGameFolder(string mainGameFolder, ServerType serverType)
    {
        var gameDataPath = ExtractorUtilities.GetBinFilePath(
            ResolveMainGameServerFolder(mainGameFolder, serverType));
        var itemsBinFilePath = Path.Combine(gameDataPath, "items.bin");
        var mobsBinFilePath = Path.Combine(gameDataPath, "mobs.bin");
        var spellsBinFilePath = Path.Combine(gameDataPath, "spells.bin");
        var mistsBinFilePath = Path.Combine(gameDataPath, "mists.bin");
        var worldBinFilePath = Path.Combine(gameDataPath, "cluster", "world.bin");

        return File.Exists(itemsBinFilePath)
               && File.Exists(mobsBinFilePath)
               && File.Exists(spellsBinFilePath)
               && File.Exists(mistsBinFilePath)
               && File.Exists(worldBinFilePath);
    }

    public static string GetGameDataFilePath(
        string mainGameFolder,
        ServerType serverType,
        params string[] relativePath)
    {
        var normalizedRelativePath = relativePath
            .SelectMany(path => path.Split(
                ['\\', '/'],
                StringSplitOptions.RemoveEmptyEntries))
            .ToArray();
        return Path.Combine(
            [
                ExtractorUtilities.GetBinFilePath(
                    ResolveMainGameServerFolder(mainGameFolder, serverType)),
                .. normalizedRelativePath
            ]);
    }

    public static string ResolveMainGameServerFolder(
        string mainGameFolder,
        ServerType serverType)
    {
        var root = Path.GetFullPath(
            string.IsNullOrWhiteSpace(mainGameFolder)
                ? "."
                : mainGameFolder.Replace("'", ""));
        var serverFolderName = GetServerTypeString(serverType);
        var candidates = new[]
        {
            root,
            Path.Combine(root, serverFolderName),
            Path.Combine(root, $"{serverFolderName}_x64")
        };

        return candidates.FirstOrDefault(candidate =>
                   Directory.Exists(
                       Path.Combine(candidate, "Albion-Online_Data")))
               ?? Path.Combine(root, serverFolderName);
    }

    public void Dispose()
    {
        _localizationData.Dispose();
        GC.SuppressFinalize(this);
    }
}
