using System;
using System.Collections.Generic;

namespace Studio
{
    public enum Language { Chinese, English, Japanese }

    // Words that stay on the panel for a while. They are put together again only when the language changes.
    public sealed class Said
    {
        readonly Func<string> say;
        Language language;
        string text;

        public Said(Func<string> say) => this.say = say;

        public string Text
        {
            get
            {
                if (text != null && language == Words.Language) return text;
                language = Words.Language;
                return text = say();
            }
        }
    }

    // Everything the panel says. The Chinese text in the code is also the name under which the others are found.
    // Text after a bar tells two meanings of the same Chinese apart and is never shown.
    public static partial class Words
    {
        public static Language Language = Language.Chinese;
        static Dictionary<string, int> rows;

        public static string T(string chinese) => In(Language, chinese);

        public static string F(string chinese, params object[] values) => string.Format(T(chinese), values);

        public static bool Has(string chinese) => Rows.ContainsKey(chinese);

        public static IEnumerable<string> All => Rows.Keys;

        public static string In(Language language, string chinese)
        {
            if (language != Language.Chinese && Rows.TryGetValue(chinese, out int row)) return Table[row + (int)language];
            int bar = chinese.IndexOf('|');
            return bar < 0 ? chinese : chinese.Substring(0, bar);
        }

        static Dictionary<string, int> Rows
        {
            get
            {
                if (rows != null) return rows;
                var found = new Dictionary<string, int>();
                for (int i = 0; i < Table.Length; i += 3) found.Add(Table[i], i);
                return rows = found;
            }
        }
    }
}
