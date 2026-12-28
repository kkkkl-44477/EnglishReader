using System;
using System.Collections.Generic;
using System.Text;

namespace EnglishReader
{
    public struct HotkeySpec
    {
        public uint Modifiers;
        public uint VirtualKey;
        public string Canonical;
    }

    /// <summary>
    /// Parses accelerator strings such as "Ctrl+Alt+D". Pure logic, easily unit tested.
    /// </summary>
    public static class HotkeyParser
    {
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        public static string[] AvailableKeys()
        {
            List<string> keys = new List<string>();
            for (char c = 'A'; c <= 'Z'; c++) keys.Add(c.ToString());
            for (char c = '0'; c <= '9'; c++) keys.Add(c.ToString());
            for (int i = 1; i <= 12; i++) keys.Add("F" + i.ToString());
            return keys.ToArray();
        }

        public static bool TryParse(string text, out HotkeySpec spec, out string error)
        {
            spec = new HotkeySpec();
            error = "";
            if (string.IsNullOrWhiteSpace(text))
            {
                error = "快捷键不能为空。";
                return false;
            }
            string[] rawParts = text.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (rawParts.Length < 2)
            {
                error = "快捷键至少需要一个修饰键和一个主键。";
                return false;
            }
            uint modifiers = 0;
            string keyName = null;
            for (int i = 0; i < rawParts.Length; i++)
            {
                string part = rawParts[i].Trim();
                if (part.Length == 0) continue;
                string lower = part.ToLowerInvariant();
                uint bit = 0;
                if (lower == "ctrl" || lower == "control") bit = MOD_CONTROL;
                else if (lower == "alt") bit = MOD_ALT;
                else if (lower == "shift") bit = MOD_SHIFT;
                else if (lower == "win" || lower == "windows") bit = MOD_WIN;
                if (bit != 0)
                {
                    if ((modifiers & bit) != 0)
                    {
                        error = "修饰键重复：" + part;
                        return false;
                    }
                    modifiers |= bit;
                    continue;
                }
                string normalizedKey;
                uint vk;
                if (!TryParseKey(part, out normalizedKey, out vk))
                {
                    error = "不支持的快捷键主键：" + part;
                    return false;
                }
                if (keyName != null)
                {
                    error = "快捷键只能包含一个主键。";
                    return false;
                }
                keyName = normalizedKey;
                spec.VirtualKey = vk;
            }
            if (modifiers == 0)
            {
                error = "至少需要一个修饰键（Ctrl、Alt、Shift 或 Win）。";
                return false;
            }
            if (keyName == null)
            {
                error = "缺少快捷键主键。";
                return false;
            }
            spec.Modifiers = modifiers;
            spec.Canonical = Format(modifiers, keyName);
            return true;
        }

        private static bool TryParseKey(string part, out string normalizedKey, out uint vk)
        {
            normalizedKey = "";
            vk = 0;
            if (part.Length == 1)
            {
                char c = char.ToUpperInvariant(part[0]);
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                {
                    normalizedKey = c.ToString();
                    vk = (uint)c;
                    return true;
                }
                return false;
            }
            if (part[0] == 'F' || part[0] == 'f')
            {
                int number;
                if (int.TryParse(part.Substring(1), out number) && number >= 1 && number <= 24 && part.Substring(1) == number.ToString())
                {
                    normalizedKey = "F" + number.ToString();
                    vk = (uint)(0x70 + number - 1);
                    return true;
                }
            }
            return false;
        }

        public static string Format(uint modifiers, string keyName)
        {
            List<string> parts = new List<string>();
            if ((modifiers & MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((modifiers & MOD_ALT) != 0) parts.Add("Alt");
            if ((modifiers & MOD_SHIFT) != 0) parts.Add("Shift");
            if ((modifiers & MOD_WIN) != 0) parts.Add("Win");
            parts.Add(keyName);
            return string.Join("+", parts.ToArray());
        }
    }
}
