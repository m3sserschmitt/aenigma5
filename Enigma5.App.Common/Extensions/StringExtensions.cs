/*
    Aenigma - Federated messaging system
    Copyright © 2023-2026 Romulus-Emanuel Ruja <romulus.ruja@aenigma.ro>

    This file is part of Aenigma project.

    Aenigma is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Aenigma is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with Aenigma.  If not, see <https://www.gnu.org/licenses/>.
*/

using System.Text.RegularExpressions;
using QRCoder;
using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;

namespace Enigma5.App.Common.Extensions;

public static partial class StringExtensions
{
    public static bool MatchUrl(this string? url, IPAddress ipAddress, int port)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsedUrl))
        {
            return false;
        }

        if (!IPAddress.TryParse(parsedUrl.Host, out var parsedIpAddress))
        {
            return false;
        }

        // 0.0.0.0 and [::] both stand for every address, as they do for Kestrel.
        if (parsedIpAddress.Equals(IPAddress.Any) || parsedIpAddress.Equals(IPAddress.IPv6Any))
        {
            return parsedUrl.Port == port;
        }

        return parsedIpAddress.Normalize().Equals(ipAddress.Normalize()) && parsedUrl.Port == port;
    }

    private static readonly Regex OnionRegex = OnionAddressRegex();

    public static bool IsValidOnionAddress(this string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        return OnionRegex.IsMatch(value);
    }

    public static bool IsValidOnionUrl(this string? value)
    => !string.IsNullOrWhiteSpace(value)
    && Uri.TryCreate(value, UriKind.Absolute, out var sourceUri)
    && sourceUri.Host.IsValidOnionAddress();

    public static string ToQrCode(this string text, int pixelsPerModule = 20)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.Q);

        var qrCode = new PngByteQRCode(data);
        byte[] pngBytes = qrCode.GetGraphic(pixelsPerModule);

        return $"data:image/png;base64,{Convert.ToBase64String(pngBytes)}";
    }

    public static bool IsValidAddress(this string? address)
    => !string.IsNullOrWhiteSpace(address) && AddressRegex().IsMatch(address);

    // Trimmed, lowercase address, or null if the value is not a valid address.
    public static string? NormalizeAddress(this string? address)
    {
        var normalized = address?.Trim().ToLowerInvariant();
        return normalized.IsValidAddress() ? normalized : null;
    }

    public static bool IsValidGuid(this string? value)
    => Guid.TryParse(value, out _);

    // Canonical lowercase form (the one Guid.ToString() produces), or null if the value is not a GUID.
    public static string? NormalizeGuid(this string? value)
    => Guid.TryParse(value, out var guid) ? guid.ToString() : null;

    // Tags of shared data and files are GUIDs.
    public static string? NormalizeTag(this string? tag)
    => tag.NormalizeGuid();

        private static bool IsValidKey(this string? key, Func<Regex> regex)
    => key.GetKeyBase64Content(regex).IsValidBase64();

    private static string? GetKeyBase64Content(this string? key, Func<Regex> regex)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return null;
            }

            var matches = regex.Invoke().Match(key);

            if (matches.Success)
            {
                return matches.Groups[1].Value.Replace("\n", string.Empty).Replace("\r", string.Empty).Replace(" ", string.Empty);
            }

            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // A public key is read in one place and in one way only. The address of a key is computed from the
    // result, and the native library receives the result written out again (NormalizePublicKey), never
    // the text a caller sent. Two readers of the same text can therefore not disagree about which key it holds.
    //
    // Accepted is a single PEM block with the label PUBLIC KEY and nothing but white space around it, whose
    // content is the DER form of an RSA SubjectPublicKeyInfo, without anything after it and exactly as an
    // encoder writes it, for a key of an accepted size.
    private static byte[]? ParsePublicKey(this string? publicKey)
    {
        if (string.IsNullOrWhiteSpace(publicKey) || publicKey.Length > Constants.MaxPublicKeyLength)
        {
            return null;
        }

        try
        {
            var match = PublicKeyRegex().Match(publicKey);
            if (!match.Success)
            {
                return null;
            }

            var content = match.Groups[1].Value.Replace("\n", string.Empty).Replace("\r", string.Empty);
            var der = new byte[content.Length];
            if (!Convert.TryFromBase64String(content, der, out var length))
            {
                return null;
            }
            der = der[..length];

            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(der, out var bytesRead);
            if (bytesRead != der.Length
                || rsa.KeySize < Constants.MinPublicKeySize
                || rsa.KeySize > Constants.MaxPublicKeySize
                || !rsa.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(der))
            {
                return null;
            }

            return der;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static bool IsValidPublicKey(this string? publicKey) => publicKey.ParsePublicKey() is not null;

    // The one text form of a public key that is handed to the native library, or null if the value is not a public key.
    public static string? NormalizePublicKey(this string? publicKey)
    => publicKey.ParsePublicKey() is byte[] der ? PemEncoding.WriteString("PUBLIC KEY", der) : null;

    public static bool IsValidPrivateKey(this string? privateKey) => privateKey.IsValidKey(PrivateKeyRegex);

    public static string? GetPublicKeyBase64(this string? publicKey)
    => publicKey.ParsePublicKey() is byte[] der ? Convert.ToBase64String(der) : null;

    [GeneratedRegex(@"^-----BEGIN(?: [A-Z]+)* PRIVATE KEY-----\s*([A-Za-z0-9+/=\r\n]+?)\s*-----END(?: [A-Z]+)* PRIVATE KEY-----$", RegexOptions.Multiline)]
    private static partial Regex PrivateKeyRegex();

    // The whole text, not a line of it: \A and \z, and no Multiline option.
    [GeneratedRegex(@"\A\s*-----BEGIN PUBLIC KEY-----\s*([A-Za-z0-9+/=\r\n]+?)\s*-----END PUBLIC KEY-----\s*\z")]
    private static partial Regex PublicKeyRegex();

    public static bool IsValidBase64(this string? data) => !string.IsNullOrWhiteSpace(data) && Base64.IsValid(data);

    // \z, not $: $ also matches before a line feed at the end.
    [GeneratedRegex(@"\A[a-f0-9]{64}\z")]
    private static partial Regex AddressRegex();

    [GeneratedRegex(@"\A(?:[a-z2-7]{16}|[a-z2-7]{56})\.onion\z", RegexOptions.IgnoreCase | RegexOptions.Compiled, "en-US")]
    private static partial Regex OnionAddressRegex();
}
