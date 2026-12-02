using Newtonsoft.Json;
using System.Xml;
using Formatting = Newtonsoft.Json.Formatting;

namespace StatisticAnalysisTool.Extractor;

internal class BinaryDumper
{
    public static async Task ExtractAsJsonAsync(string mainGameFolder, string outputFolderPath, string[] binFileNamesToExtract)
    {
        var allFiles = GetBinFilePaths(mainGameFolder, binFileNamesToExtract);

        foreach (string binFilePath in allFiles)
        {
            await DecryptBinFileAsJsonAsync(outputFolderPath, binFilePath);
        }
    }

    public static async Task ExtractAsXmlAsync(string mainGameFolder, string outputFolderPath, string[] binFileNamesToExtract)
    {
        var allFiles = GetBinFilePaths(mainGameFolder, binFileNamesToExtract);

        foreach (string binFilePath in allFiles)
        {
            await DecryptBinFileAsXmlAsync(outputFolderPath, binFilePath);
        }
    }

    private static string[] GetBinFilePaths(string mainGameFolder, IEnumerable<string> binFileNamesToExtract)
    {
        return binFileNamesToExtract.Select(fileName =>
            {
                var relativePath = fileName
                    .Split(
                        ['\\', '/'],
                        StringSplitOptions.RemoveEmptyEntries)
                    .ToArray();
                relativePath[^1] = $"{relativePath[^1]}.bin";
                return Path.Combine(
                    [
                        ExtractorUtilities.GetBinFilePath(mainGameFolder),
                        .. relativePath
                    ]);
            })
            .ToArray();
    }

    private static async Task DecryptBinFileAsJsonAsync(string outputFolderPath, string binFilePath)
    {
        var binFileWoe = Path.GetFileNameWithoutExtension(binFilePath);

        if (binFileWoe.StartsWith("profanity", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var finalJsonPath = Path.Combine(outputFolderPath, binFileWoe + ".json");

        await using var memoryStream = new MemoryStream();
        await BinaryDecrypter.DecryptBinaryFileAsync(binFilePath, memoryStream);
        memoryStream.Position = 0;

        var xmlDocument = new XmlDocument();
        var xmlReaderSettings = new XmlReaderSettings
        {
            IgnoreComments = true
        };
        using (var xmlReader = XmlReader.Create(memoryStream, xmlReaderSettings))
        {
            xmlDocument.Load(xmlReader);
        }

        await using var fileStream = new FileStream(
            finalJsonPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            65_536);
        await using var streamWriter = new StreamWriter(fileStream, new System.Text.UTF8Encoding(false), 65_536);
        using var jsonWriter = new JsonTextWriter(streamWriter)
        {
            Formatting = Formatting.Indented
        };
        var serializer = new JsonSerializer { Formatting = Formatting.Indented };
        serializer.Converters.Add(new Newtonsoft.Json.Converters.XmlNodeConverter());
        serializer.Serialize(jsonWriter, xmlDocument);
        await jsonWriter.FlushAsync().ConfigureAwait(false);
    }

    private static async Task DecryptBinFileAsXmlAsync(string outputFolderPath, string binFilePath)
    {
        var binFileWoe = Path.GetFileNameWithoutExtension(binFilePath);

        if (binFileWoe.StartsWith("profanity", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var finalXmlPath = Path.Combine(outputFolderPath, binFileWoe + ".xml");

        await using var memoryStream = new MemoryStream();
        await BinaryDecrypter.DecryptBinaryFileAsync(binFilePath, memoryStream);
        memoryStream.Position = 0;

        var xmlDocument = new XmlDocument();
        var xmlReaderSettings = new XmlReaderSettings
        {
            IgnoreComments = true
        };
        var xmlReader = XmlReader.Create(memoryStream, xmlReaderSettings);
        xmlDocument.Load(xmlReader);

        await using var writer = XmlWriter.Create(finalXmlPath, new XmlWriterSettings
        {
            Indent = true,
            Async = true
        });

        xmlDocument.Save(writer);
    }
}
