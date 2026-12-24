using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

// One exact range per request. The caller owns the transient payload.
internal static class StockScaledTextureSource
{
    internal static string DataRoot(string dataPath, bool appBundle)
    {
        if (!appBundle) return dataPath;
        var bundled = Path.Combine(dataPath, "Resources", "Data");
        return Directory.Exists(bundled) ? bundled : dataPath;
    }

    internal static Task<byte[]> Read(string dataRoot, string name, long offset, int length, string hash,
                                      CancellationToken cancellation)
    {
        if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name ||
            !name.EndsWith(".assets.resS", StringComparison.Ordinal) ||
            offset < 0 || length <= 0 || length > 64 * 1024 * 1024 || hash == null || hash.Length != 64)
            throw new ArgumentException("Invalid stock texture range");
        return Task.Run(async () =>
        {
            cancellation.ThrowIfCancellationRequested();
            using (var input = new FileStream(Path.Combine(dataRoot, name), FileMode.Open, FileAccess.Read,
                                              FileShare.Read, 64 * 1024, FileOptions.Asynchronous))
            {
                if (offset > input.Length - length)
                    throw new EndOfStreamException(name);
                input.Position = offset;
                var payload = new byte[length];
                int received = 0;
                while (received != length)
                {
                    int count = await input.ReadAsync(payload, received, length - received, cancellation)
                                           .ConfigureAwait(false);
                    if (count == 0)
                        throw new EndOfStreamException(name);
                    received += count;
                }
                var actual = BitConverter.ToString(ComputeHash(payload)).Replace("-", "");
                if (!string.Equals(hash, actual, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Stock texture digest mismatch in " + name);
                cancellation.ThrowIfCancellationRequested();
                return payload;
            }
        }, cancellation);
    }

    internal static byte[] ComputeHash(byte[] payload)
    {
        if (Environment.OSVersion.Platform == PlatformID.Win32NT)
        {
            try
            {
                IntPtr provider;
                if (BCryptOpenAlgorithmProvider(out provider, "SHA256", null, 0) == 0)
                {
                    try
                    {
                        var output = new byte[32];
                        if (BCryptHash(provider, IntPtr.Zero, 0, payload, payload.Length, output, output.Length) == 0)
                            return output;
                    }
                    finally
                    {
                        BCryptCloseAlgorithmProvider(provider, 0);
                    }
                }
            }
            catch (EntryPointNotFoundException)
            {
                // Older Windows versions expose the provider without one-shot hashing.
            }
            catch (DllNotFoundException)
            {
                // The managed SHA-256 path is also used outside Windows.
            }
        }
        using (var sha = SHA256.Create())
            return sha.ComputeHash(payload);
    }

    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm, string identifier, string implementation, int flags);

    [DllImport("bcrypt.dll", ExactSpelling = true)]
    static extern int BCryptHash(IntPtr algorithm, IntPtr secret, int secretLength,
                                 [In] byte[] data, int dataLength, [Out] byte[] digest, int digestLength);

    [DllImport("bcrypt.dll", ExactSpelling = true)]
    static extern int BCryptCloseAlgorithmProvider(IntPtr algorithm, int flags);
}
