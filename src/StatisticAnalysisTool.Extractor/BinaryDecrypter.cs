using System.IO.Compression;
using System.Security.Cryptography;

namespace StatisticAnalysisTool.Extractor;

internal static class BinaryDecrypter
{
    private static readonly byte[] Key = { 48, 239, 114, 71, 66, 242, 4, 50 };
    private static readonly byte[] Iv = { 14, 166, 220, 137, 219, 237, 220, 79 };

    public static async Task DecryptBinaryFileAsync(string inputPath, Stream outputStream)
    {
        await using var inputFile = new FileStream(
            inputPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            65_536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var tDes = DES.Create();
        tDes.IV = Iv;
        tDes.Mode = CipherMode.CBC;
        tDes.Key = Key;
        using var decryptor = tDes.CreateDecryptor();
        await using var cryptoStream = new CryptoStream(inputFile, decryptor, CryptoStreamMode.Read);
        await using var decompression = new GZipStream(cryptoStream, CompressionMode.Decompress);
        await decompression.CopyToAsync(outputStream, 65_536).ConfigureAwait(false);
    }

    public static async Task<MemoryStream> DecryptAndDecompressAsync(string inputPath)
    {
        var outputMemoryStream = new MemoryStream();
        try
        {
            await DecryptBinaryFileAsync(inputPath, outputMemoryStream).ConfigureAwait(false);
            outputMemoryStream.Position = 0;
            return outputMemoryStream;
        }
        catch
        {
            await outputMemoryStream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
