using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Sangha.Core.Platform;

/// <summary>
/// Encrypts backup files with a passphrase (AES-256-GCM, key from PBKDF2-SHA256).
/// The file is cut into 1 MB chunks, each sealed separately; the chunk number and a last-chunk mark are
/// authenticated, so a file that is cut short, reordered or altered will not decrypt.
/// Layout: "SGBK" 1 | salt 16 | nonce prefix 8 | { length 4 | ciphertext | tag 16 } ...
/// </summary>
public static class BackupCrypto
{
    private static readonly byte[] Magic = "SGBK"u8.ToArray();
    private const byte Version = 1;
    private const int Chunk = 1 << 20;
    private const int Iterations = 210_000;
    public const string Extension = ".enc";

    private static byte[] Key(string passphrase, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, Iterations, HashAlgorithmName.SHA256, 32);

    private static byte[] Nonce(byte[] prefix, uint counter)
    {
        var n = new byte[12];
        prefix.CopyTo(n, 0);
        BinaryPrimitives.WriteUInt32BigEndian(n.AsSpan(8), counter);
        return n;
    }

    private static byte[] Aad(uint counter, bool last)
    {
        var a = new byte[5];
        BinaryPrimitives.WriteUInt32BigEndian(a, counter);
        a[4] = last ? (byte)1 : (byte)0;
        return a;
    }

    public static async Task EncryptAsync(Stream input, Stream output, string passphrase, CancellationToken ct = default)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var prefix = RandomNumberGenerator.GetBytes(8);
        using var aes = new AesGcm(Key(passphrase, salt), 16);
        await output.WriteAsync(Magic, ct);
        output.WriteByte(Version);
        await output.WriteAsync(salt, ct);
        await output.WriteAsync(prefix, ct);

        var buffer = new byte[Chunk];
        var next = new byte[Chunk];
        var len = await ReadFullAsync(input, buffer, ct);
        uint counter = 0;
        while (true)
        {
            var nextLen = len == Chunk ? await ReadFullAsync(input, next, ct) : 0;
            var last = nextLen == 0;
            var cipher = new byte[len];
            var tag = new byte[16];
            aes.Encrypt(Nonce(prefix, counter), buffer.AsSpan(0, len), cipher, tag, Aad(counter, last));
            var lenBytes = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(lenBytes, len);
            await output.WriteAsync(lenBytes, ct);
            await output.WriteAsync(cipher, ct);
            await output.WriteAsync(tag, ct);
            if (last) break;
            (buffer, next) = (next, buffer);
            len = nextLen;
            counter++;
        }
    }

    public static async Task DecryptAsync(Stream input, Stream output, string passphrase, CancellationToken ct = default)
    {
        var head = new byte[4 + 1 + 16 + 8];
        if (await ReadFullAsync(input, head, ct) != head.Length || !head.AsSpan(0, 4).SequenceEqual(Magic) || head[4] != Version)
            throw new InvalidDataException("This is not a Sangha backup file, or it is from a newer version.");
        var salt = head[5..21];
        var prefix = head[21..29];
        using var aes = new AesGcm(Key(passphrase, salt), 16);
        var lenBytes = new byte[4];
        uint counter = 0;
        while (true)
        {
            if (await ReadFullAsync(input, lenBytes, ct) != 4) throw new InvalidDataException("The backup file is cut short.");
            var len = BinaryPrimitives.ReadInt32BigEndian(lenBytes);
            if (len < 0 || len > Chunk) throw new InvalidDataException("The backup file is damaged.");
            var cipher = new byte[len];
            var tag = new byte[16];
            if (await ReadFullAsync(input, cipher, ct) != len || await ReadFullAsync(input, tag, ct) != 16)
                throw new InvalidDataException("The backup file is cut short.");
            // The last chunk is the one followed by nothing
            var last = input.Position == input.Length;
            var plain = new byte[len];
            try { aes.Decrypt(Nonce(prefix, counter), cipher, tag, plain, Aad(counter, last)); }
            catch (AuthenticationTagMismatchException)
            {
                throw new CryptographicException("Wrong backup key, or the file has been changed.");
            }
            await output.WriteAsync(plain, ct);
            if (last) break;
            counter++;
        }
    }

    private static async Task<int> ReadFullAsync(Stream s, byte[] buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await s.ReadAsync(buffer.AsMemory(total), ct);
            if (n == 0) break;
            total += n;
        }
        return total;
    }
}

/// <summary>Which backup files to keep: recent days, Sundays, and the first of each month.</summary>
public static class BackupRetention
{
    /// <param name="files">File stamps (local time the backup was taken).</param>
    /// <returns>The stamps to delete.</returns>
    public static IReadOnlyList<DateTime> ToDelete(IEnumerable<DateTime> files, DateTime now, int days, int weeks, int months)
    {
        var all = files.OrderByDescending(f => f).ToList();
        var keep = new HashSet<DateTime>();
        // Newest copy of each of the last `days` days that have backups
        foreach (var g in all.GroupBy(f => f.Date).Take(days)) keep.Add(g.First());
        // Newest copy taken on each of the last `weeks` Sundays
        foreach (var g in all.Where(f => f.DayOfWeek == DayOfWeek.Sunday).GroupBy(f => f.Date).Take(weeks)) keep.Add(g.First());
        // Earliest copy of each of the last `months` months
        foreach (var g in all.GroupBy(f => new DateTime(f.Year, f.Month, 1)).Take(months)) keep.Add(g.Min());
        // Anything from the last day is kept regardless
        keep.UnionWith(all.Where(f => now - f < TimeSpan.FromDays(1)));
        return all.Where(f => !keep.Contains(f)).ToList();
    }
}
