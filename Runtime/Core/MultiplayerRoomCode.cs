using System;
using System.Text;

namespace HiddenSwitch.MultiplayerBackend
{
    /// <summary>
    /// Shared room code validation, generation, and QR/deep-link extraction across
    /// Tennis/MiniGolf 4-letter codes (ACFHKMNPRTWXY) and Dinky Diner 8-char Crockford codes.
    /// </summary>
    public static class MultiplayerRoomCode
    {
        public const string FourLetterAlphabet = "ACFHKMNPRTWXY";
        public const string CrockfordAlphabet = "0123456789abcdefghjkmnpqrstvwxyz";

        public static bool IsRoomInputCharacter(char c)
        {
            char upper = char.ToUpperInvariant(c);
            char lower = char.ToLowerInvariant(c);
            return FourLetterAlphabet.IndexOf(upper) >= 0 ||
                   CrockfordAlphabet.IndexOf(lower) >= 0 ||
                   Uri.IsHexDigit(c);
        }

        public static string GenerateFourLetter(ReadOnlySpan<byte> randomBytes)
        {
            if (randomBytes.Length < 4)
                throw new ArgumentException("Requires at least 4 random bytes.", nameof(randomBytes));
            Span<char> chars = stackalloc char[4];
            for (int i = 0; i < 4; i++)
                chars[i] = FourLetterAlphabet[randomBytes[i] % FourLetterAlphabet.Length];
            return new string(chars);
        }

        public static string GenerateFourLetter()
        {
            Span<byte> bytes = stackalloc byte[4];
            Guid.NewGuid().TryWriteBytes(stackalloc byte[16]);
            var guidBytes = Guid.NewGuid().ToByteArray();
            bytes[0] = guidBytes[0];
            bytes[1] = guidBytes[1];
            bytes[2] = guidBytes[2];
            bytes[3] = guidBytes[3];
            return GenerateFourLetter(bytes);
        }

        public static string GenerateCrockford8(byte[] fortyBits)
        {
            if (fortyBits == null || fortyBits.Length != 5)
                throw new ArgumentException("A Crockford-8 room id takes exactly 5 random bytes.", nameof(fortyBits));

            ulong bits = 0;
            for (int i = 0; i < 5; i++)
                bits = (bits << 8) | fortyBits[i];

            var sb = new StringBuilder(8);
            for (int index = 7; index >= 0; index--)
                sb.Append(CrockfordAlphabet[(int)((bits >> (index * 5)) & 31)]);
            return sb.ToString();
        }

        public static string ValidFourLetterOrHexCode(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim().ToUpperInvariant();
            if (value.Length == 4)
            {
                for (int i = 0; i < 4; i++)
                    if (FourLetterAlphabet.IndexOf(value[i]) < 0) return null;
                return value;
            }
            if (value.Length == 8)
            {
                for (int i = 0; i < 8; i++)
                    if (!Uri.IsHexDigit(value[i])) return null;
                return value;
            }
            return null;
        }

        public static string ExtractRoomFromScannedOrUrl(string value, string expectedGameUrl = null)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string direct = ValidFourLetterOrHexCode(value);
            if (direct != null) return direct;

            if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri))
                return null;

            if (!string.IsNullOrWhiteSpace(expectedGameUrl) && Uri.TryCreate(expectedGameUrl, UriKind.Absolute, out var expected))
            {
                if (!string.Equals(uri.Scheme, expected.Scheme, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(uri.Host, expected.Host, StringComparison.OrdinalIgnoreCase) ||
                    uri.Port != expected.Port ||
                    uri.UserInfo.Length != 0 ||
                    !string.Equals(uri.AbsolutePath.TrimEnd('/'), expected.AbsolutePath.TrimEnd('/'), StringComparison.Ordinal))
                {
                    return null;
                }
            }

            string query = uri.Query;
            if (string.IsNullOrEmpty(query)) return null;
            string trimmed = query[0] == '?' ? query.Substring(1) : query;
            foreach (string part in trimmed.Split('&'))
            {
                if (string.IsNullOrEmpty(part)) continue;
                int eq = part.IndexOf('=');
                string key = eq >= 0 ? Uri.UnescapeDataString(part.Substring(0, eq)) : Uri.UnescapeDataString(part);
                if (!string.Equals(key, "room", StringComparison.Ordinal)) continue;
                string rawRoom = eq >= 0 ? Uri.UnescapeDataString(part.Substring(eq + 1)) : string.Empty;
                int sep = rawRoom.IndexOf('_');
                string candidate = sep == 4 ? rawRoom.Substring(0, 4) : rawRoom;
                return ValidFourLetterOrHexCode(candidate);
            }
            return null;
        }
    }
}
