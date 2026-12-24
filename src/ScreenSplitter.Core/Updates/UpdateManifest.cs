// ============================================================================
//  ScreenSplitter - signed description of a release (update.json)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Updates are installed with administrator rights, so the download location is not
//  trusted: update.json carries version, size and SHA-256 of every file and is signed
//  with the key of the release computer. Only the public key is in the program, so
//  not even a hijacked GitHub account can push a manipulated update.
// ============================================================================
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenSplitter.Core.Updates;

/// <summary>One file of a release. <paramref name="Platform"/> is a .NET runtime identifier, e.g. "win-x64".</summary>
public sealed record UpdateFile(string Platform, string Name, long Size, string Sha256);

/// <summary>The signed content of update.json.</summary>
public sealed record UpdateManifest(string Product, string Version, UpdateFile[] Files)
{
    public const string ProductName = "ScreenSplitter";
    private const long MaxFileSize = 500_000_000;

    /// <summary>Public half (RSA, PKCS#1) of the release key. build/Publish-Release.ps1 refuses to sign with any other key.</summary>
    public const string PublicKey =
        "MIIBigKCAYEAwBSMNmLD4uSLb1+T806+SmUxJIjvwyMU8Vczke1Jo540aGepTli+AD8QWOtEJEJqHvxzH8YJPaYPjnC0VsH7b1phGBKwVA8MfpWc4aPla1PUY5p2+h/+UJ6Ec7AU0Bc+VcGLZF10xz4dlIGM0Vz9RI1rjufZy2qSYV/+EPEp1sBuOnj7pkCFpNJ74bOMAPB68sp8YowqV8tU/SiOMDbpFE4e5ZD0YUpHAEdqNnzzMy1P+j8fwXxwUtrEYfpQcbey5ZS2Q8r7SiJhy9byRVdlUZJI14wIvKQD4Fozz0RPWAEzppLIR5TroGN95hmU6QNPKiFZq9qEkoYmh2ODD1o/jtO4SuUtyD23tJ96P2JVbOvGJPWVv4wIGBTc+6vdMz4YUHOBqUFwVbvc5QQQIu7Ag8NkeGY37A1GJwbXZWHqxN6Xnsc7F7vLadoeenZ7wpUNHi1yW54VRMc0e6tm2jFEmzT0n0UL0uD0N/ySJbJcVce7hXDO17SFbTWmrJnrS3vBAgMBAAE=";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Envelope(string Payload, string Signature);

    /// <summary>Version with exactly three parts (1.2 and 1.2.0.0 are the same as 1.2.0).</summary>
    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public Version ParsedVersion => Normalize(System.Version.Parse(Version));

    public UpdateFile? FileFor(string platform) => Files.FirstOrDefault(f => f.Platform == platform);

    /// <summary>Checks the signature first, then the content. Throws <see cref="InvalidDataException"/>.</summary>
    public static UpdateManifest Parse(byte[] json, string publicKey = PublicKey)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<Envelope>(json, Json);
            if (envelope?.Payload == null || envelope.Signature == null) throw new InvalidDataException("update.json is incomplete.");
            byte[] payload = Convert.FromBase64String(envelope.Payload);

            using var rsa = RSA.Create();
            rsa.ImportRSAPublicKey(Convert.FromBase64String(publicKey), out _);
            if (!rsa.VerifyData(payload, Convert.FromBase64String(envelope.Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
                throw new InvalidDataException("update.json has no valid signature.");

            var manifest = JsonSerializer.Deserialize<UpdateManifest>(payload, Json);
            if (manifest?.Files == null || manifest.Product != ProductName || !System.Version.TryParse(manifest.Version, out var _))
                throw new InvalidDataException("update.json does not describe a ScreenSplitter release.");
            foreach (var f in manifest.Files)
            {
                if (f?.Name == null || f.Platform == null || f.Sha256 == null || f.Size is <= 0 or > MaxFileSize ||
                    !Regex.IsMatch(f.Name, @"^[A-Za-z0-9][A-Za-z0-9._-]{0,120}\z") || !Regex.IsMatch(f.Sha256, @"^[0-9a-fA-F]{64}\z"))
                    throw new InvalidDataException("update.json contains an invalid file entry.");
            }
            return manifest;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or CryptographicException)
        {
            throw new InvalidDataException("update.json is not readable: " + ex.Message, ex);
        }
    }

    /// <summary>Creates update.json content (used by tests; releases are signed by the PowerShell script).</summary>
    public byte[] Sign(RSA key)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(this, Json);
        byte[] signature = key.SignData(payload, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new Envelope(Convert.ToBase64String(payload), Convert.ToBase64String(signature)), Json));
    }
}
