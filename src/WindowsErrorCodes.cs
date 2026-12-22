using System;
using System.Text;
using System.Text.RegularExpressions;

internal static class WindowsErrorCodes
{
    // 1. Hexadecimal literals: 0x0, 0x80070005, 64-bit pointers 0x00007FF81A2B0000.
    // Guards against Russian words starting with "ох..." (e.g. "охов", "охав", "охрана").
    static readonly Regex HexCode = new Regex(
        @"(?<![\w/\\.-])[0OoОо][xXХх][0-9A-Fa-fOoОоАаВвСсЕе]{1,16}(?![\w/\\-]|\.[\w])",
        RegexOptions.CultureInvariant);

    // 2. GUID / UUID (8-4-4-4-12 hex groups).
    static readonly Regex GuidCode = new Regex(
        @"(?<![\w/\\.-])[0-9A-Fa-fOoОоАаВвСсЕе]{8}(?:-[0-9A-Fa-fOoОоАаВвСсЕе]{4}){3}-[0-9A-Fa-fOoОоАаВвСсЕе]{12}(?![\w/\\-])",
        RegexOptions.CultureInvariant);

    // 3. Compound numeric sequences: dates (05.12.2026), times (07:51:09), IPs (192.168.0.1),
    // decimals (0,25 / 120,00), ranges/ratios (0/10, 80:8080) with NO non-O letters attached.
    static readonly Regex CompoundNumeric = new Regex(
        @"(?<![A-Za-zА-Яа-яЁё0-9_])[0-9OoОо]+(?:[.,:/][0-9OoОо]+)+(?![A-Za-zА-Яа-яЁё0-9_])",
        RegexOptions.CultureInvariant);

    // 4. Space-separated thousands with decimal cents/kopeks: "15 ООО,ОО" or "1 ООО.5О".
    static readonly Regex SpacedThousandsDecimal = new Regex(
        @"(?<![A-Za-zА-Яа-яЁё0-9_])\d{1,3}(?:[ \t]+[0-9OoОо]{3})+(?:[.,][0-9OoОо]{1,4})(?![A-Za-zА-Яа-яЁё0-9_])",
        RegexOptions.CultureInvariant);

    // 5. Space-separated thousands before explicit units/currency: "15 ООО ₽", "2 ООО МБ", "1 ООО руб".
    static readonly Regex SpacedThousandsWithUnit = new Regex(
        @"(?<![A-Za-zА-Яа-яЁё0-9_])\d{1,3}(?:[ \t]+[0-9OoОо]{3})+(?=[ \t]*(?:%|‰|₽|\$|€|руб\.?|р\.|шт\.?|px|пт|мс|с\b|КБ|МБ|ГБ|ТБ|байт|KB|MB|GB|TB|Гц|МГц|ГГц))",
        RegexOptions.CultureInvariant);

    // 6. Pure digit+O tokens containing at least one real digit [0-9] and NO other letters:
    // e.g. "1О24", "5ОО", "ОО7", "О8", "8О8О", "4О4". Excludes "O2" and "O3" (oxygen/ozone).
    static readonly Regex PureDigitAndO = new Regex(
        @"(?<![A-Za-zА-Яа-яЁё0-9_])(?=[0-9OoОо]*\d)[0-9OoОо]{2,}(?![A-Za-zА-Яа-яЁё0-9_])",
        RegexOptions.CultureInvariant);

    // 7. Letter O/О strictly between two real digits inside alphanumeric codes: "ISO9ОО1" -> "ISO9001", "A1О5B" -> "A105B".
    static readonly Regex BetweenDigits = new Regex(
        @"(?<=\d)[OoОо]+(?=\d)",
        RegexOptions.CultureInvariant);

    // 8. Version numbers with prefix v/V/версия: "v1.О", "v2.О.1", "V1О.О".
    static readonly Regex VersionToken = new Regex(
        @"\b([vV]|верси[яию]\s*)\d+(?:\.[0-9OoОо]+)+\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // 9. Document / issue / order numbers after № or #: "№ ОО42", "№ О5", "#ОО7".
    static readonly Regex NumberSignToken = new Regex(
        @"((?:№|#)\s*)([0-9OoОо]+)(?![A-Za-zА-Яа-яЁё_])",
        RegexOptions.CultureInvariant);

    // 10. Standalone O/О immediately before units, percent, or currency: "О%", "О МБ", "О px", "О ₽", "О мс".
    static readonly Regex StandaloneZeroWithUnit = new Regex(
        @"(?<![A-Za-zА-Яа-яЁё0-9_])([OoОо])(?=\s*(?:%|‰|₽|\$|€)|[ \t]+(?:px|пт|мс|КБ|МБ|ГБ|ТБ|KB|MB|GB|TB|Гц|МГц|ГГц)\b)",
        RegexOptions.CultureInvariant);

    // 11. Array/indexer or explicit equality comparison to zero: "arr[О]", "== О", "!= О", ">= О", "<= О", "= О;" / "= О)" / "= О" at line end.
    static readonly Regex IndexerZero = new Regex(
        @"(?<=[A-Za-zА-Яа-яЁё0-9_\]])\[([OoОо])\]",
        RegexOptions.CultureInvariant);

    static readonly Regex ComparisonZero = new Regex(
        @"((?:==|!=|>=|<=|=)\s*)([OoОо])(?=\s*(?:[;,)\]\r\n]|$))",
        RegexOptions.CultureInvariant);

    internal static string ReplaceAllZeroLookalikes(string input, out int replacedChars)
    {
        replacedChars = 0;
        if (string.IsNullOrEmpty(input)) return input;
        var sb = new StringBuilder(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == 'O' || c == 'o' || c == 'О' || c == 'о')
            {
                sb.Append('0');
                replacedChars++;
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    static char ToHexChar(char digit)
    {
        switch (digit)
        {
            case 'O': case 'o': case 'О': case 'о': return '0';
            case 'А': return 'A';
            case 'а': return 'a';
            case 'В': case 'в': return 'B';
            case 'С': return 'C';
            case 'с': return 'c';
            case 'Е': return 'E';
            case 'е': return 'e';
            default: return digit;
        }
    }

    static bool IsLikelyHexLiteral(string token)
    {
        // Real digit '0' or Latin 'x'/'X' in prefix strongly indicates 0x hex literal rather than Russian "ох..."
        bool hasRealZeroOrLatinX = token[0] == '0' || token[1] == 'x' || token[1] == 'X';
        string payload = token.Substring(2);
        if (payload.Length >= 4) return true;
        if (hasRealZeroOrLatinX) return true;
        for (int i = 0; i < payload.Length; i++)
        {
            char c = payload[i];
            if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F') || (c >= 'a' && c <= 'f'))
                return true;
        }
        return false;
    }

    static bool ContainsRealDigit(string s)
    {
        for (int i = 0; i < s.Length; i++)
            if (s[i] >= '0' && s[i] <= '9') return true;
        return false;
    }

    static string ZeroifyString(string token)
    {
        var sb = new StringBuilder(token.Length);
        for (int i = 0; i < token.Length; i++)
        {
            char c = token[i];
            sb.Append((c == 'O' || c == 'o' || c == 'О' || c == 'о') ? '0' : c);
        }
        return sb.ToString();
    }

    internal static string Normalize(string input, out int corrected)
    {
        corrected = 0;
        if (string.IsNullOrEmpty(input)) return input;
        int count = 0;

        // 1. Hex codes (0x...)
        string result = HexCode.Replace(input, match => {
            if (!IsLikelyHexLiteral(match.Value)) return match.Value;
            var code = new StringBuilder(match.Value[1] == 'X' ? "0X" : "0x");
            for (int i = 2; i < match.Length; i++)
                code.Append(ToHexChar(match.Value[i]));
            string value = code.ToString();
            if (value != match.Value) count++;
            return value;
        });

        // 2. GUIDs / UUIDs
        result = GuidCode.Replace(result, match => {
            if (!ContainsRealDigit(match.Value)) return match.Value;
            var sb = new StringBuilder(match.Length);
            for (int i = 0; i < match.Length; i++)
                sb.Append(ToHexChar(match.Value[i]));
            string value = sb.ToString();
            if (value != match.Value) count++;
            return value;
        });

        // 3. Space-separated thousands (before decimal or unit)
        MatchEvaluator zeroifyMatch = match => {
            string value = ZeroifyString(match.Value);
            if (value != match.Value) count++;
            return value;
        };
        result = SpacedThousandsDecimal.Replace(result, zeroifyMatch);
        result = SpacedThousandsWithUnit.Replace(result, zeroifyMatch);

        // 4. Version tokens (v1.О, версия 2.О.1)
        result = VersionToken.Replace(result, match => {
            string prefix = match.Groups[1].Value;
            string rest = ZeroifyString(match.Value.Substring(prefix.Length));
            string value = prefix + rest;
            if (value != match.Value) count++;
            return value;
        });

        // 5. Compound numeric expressions (dates, times, IPs, decimals: 05.12.2026, 07:51:00, 192.168.0.1, 0,5, 00:00)
        result = CompoundNumeric.Replace(result, match => {
            string raw = match.Value;
            // Require either at least one real digit OR all-zero time/decimal like "ОО:ОО" / "О,ОО" / "О.ОО"
            bool allZeroTimeOrMoney = !ContainsRealDigit(raw) &&
                Regex.IsMatch(raw, @"^(?:[OoОо]{2}:[OoОо]{2}(?::[OoОо]{2})?|[OoОо]{1,3}[.,][OoОо]{2})$", RegexOptions.CultureInvariant);
            if (!ContainsRealDigit(raw) && !allZeroTimeOrMoney) return raw;
            string value = ZeroifyString(raw);
            if (value != raw) count++;
            return value;
        });

        // 6. Pure digit + O/О tokens (1О24, 5ОО, О8, 4О4, 8О8О), preserving Latin "O2" and "O3" (oxygen/ozone)
        result = PureDigitAndO.Replace(result, match => {
            string raw = match.Value;
            if (raw == "O2" || raw == "O3") return raw;
            string value = ZeroifyString(raw);
            if (value != raw) count++;
            return value;
        });

        // 7. Between digits inside alphanumeric IDs (ISO9ОО1 -> ISO9001)
        result = BetweenDigits.Replace(result, zeroifyMatch);

        // 8. Document numbers after № or # (№ ОО42 -> № 0042)
        result = NumberSignToken.Replace(result, match => {
            string num = match.Groups[2].Value;
            string fixedNum = ZeroifyString(num);
            if (fixedNum != num) count++;
            return match.Groups[1].Value + fixedNum;
        });

        // 9. Standalone zero before units/percent/currency (О%, О МБ, О px, О ₽)
        result = StandaloneZeroWithUnit.Replace(result, match => {
            count++;
            return "0";
        });

        // 10. Array indexer [О] -> [0] and comparison/assignment == О -> == 0
        result = IndexerZero.Replace(result, match => {
            count++;
            return "[0]";
        });
        result = ComparisonZero.Replace(result, match => {
            count++;
            return match.Groups[1].Value + "0";
        });

        corrected = count;
        return result;
    }
}
