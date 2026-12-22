using System.Text;
using System.Text.RegularExpressions;

internal static class WindowsErrorCodes
{
    // Match a standalone eight-digit Windows code, allowing common OCR lookalikes.
    static readonly Regex Code = new Regex(
        @"(?<![\w/\\.-])[0OoОо][xXХх][0-9A-Fa-fOoОоАаВвСсЕе]{8}(?![\w/\\-]|\.[\w])",
        RegexOptions.CultureInvariant);

    internal static string Normalize(string input, out int corrected)
    {
        int count = 0;
        string result = Code.Replace(input, match => {
            var code = new StringBuilder(match.Value[1] == 'X' ? "0X" : "0x");
            for (int i = 2; i < match.Length; i++)
            {
                char digit = match.Value[i];
                switch (digit)
                {
                    case 'O': case 'o': case 'О': case 'о': digit = '0'; break;
                    case 'А': digit = 'A'; break;
                    case 'а': digit = 'a'; break;
                    case 'В': case 'в': digit = 'B'; break;
                    case 'С': digit = 'C'; break;
                    case 'с': digit = 'c'; break;
                    case 'Е': digit = 'E'; break;
                    case 'е': digit = 'e'; break;
                }
                code.Append(digit);
            }
            string value = code.ToString();
            if (value != match.Value) count++;
            return value;
        });
        corrected = count;
        return result;
    }
}
