using System;

internal static class PaBindingDisplayName
{
    internal static string Read(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        if (value[0] == '\u0001')
        {
            // FM's translated binding values carry a base64 key before the displayed name.
            int separator = value.IndexOf('\u0002', 1);
            if (separator <= 1 || value[value.Length - 1] != '\u0001') return null;
            for (int i = 1; i < separator; i++)
            {
                char ch = value[i];
                if (!(ch >= 'A' && ch <= 'Z' || ch >= 'a' && ch <= 'z' ||
                      ch >= '0' && ch <= '9' || ch == '+' || ch == '/' || ch == '=')) return null;
            }
            value = value.Substring(separator + 1, value.Length - separator - 2).Trim();
        }
        foreach (char ch in value)
            if (char.IsControl(ch)) return null;
        return value.Length == 0 ? null : value;
    }
}
