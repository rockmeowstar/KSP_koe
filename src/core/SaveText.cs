using System;
using System.Collections.Generic;
using System.IO;

namespace StockOverEngineering
{
    // Handles the unambiguous form written by the stock save writer.
    // The caller delegates all other syntax to the existing reader.
    internal static class SaveText
    {
        internal static bool TryRead(TextReader reader, out ConfigNode result)
        {
            result = null;
            var root = new ConfigNode("root");
            var parents = new Stack<ConfigNode>();
            var names = new Dictionary<int, string>();
            var current = root;
            string pendingName = null;
            for (string text; (text = reader.ReadLine()) != null;)
            {
                int comment = text.IndexOf("//", StringComparison.CurrentCulture);
                int end = comment < 0 ? text.Length : comment;
                int start = 0;
                Trim(text, ref start, ref end);
                int length = end - start;
                if (length == 0) continue;

                if (length == 1 && text[start] == '{')
                {
                    if (pendingName == null || parents.Count == 128) return false;
                    var child = new ConfigNode(pendingName);
                    current.nodes.Add(child);
                    parents.Push(current);
                    current = child;
                    pendingName = null;
                    continue;
                }
                if (pendingName != null) return false;
                if (length == 1 && text[start] == '}')
                {
                    if (parents.Count == 0) return false;
                    current = parents.Pop();
                    continue;
                }
                if (text.IndexOf("{", start, length, StringComparison.CurrentCulture) >= 0 ||
                    text.IndexOf("}", start, length, StringComparison.CurrentCulture) >= 0)
                    return false;

                int separator = text.IndexOf('=', start, length);
                if (separator < 0)
                {
                    pendingName = ShareName(names, text, start, length);
                    continue;
                }
                int keyEnd = separator;
                int valueStart = separator + 1;
                Trim(text, ref start, ref keyEnd);
                Trim(text, ref valueStart, ref end);
                var key = ShareName(names, text, start, keyEnd - start);
                var value = text.Substring(valueStart, end - valueStart);
                current.values.Add(new ConfigNode.Value(key, value));
            }

            if (pendingName != null || parents.Count != 0 || !root.HasData) return false;
            result = root;
            return true;
        }

        private static void Trim(string text, ref int start, ref int end)
        {
            while (start < end && char.IsWhiteSpace(text[start])) start++;
            while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        }

        private static string ShareName(Dictionary<int, string> names, string text, int start, int length)
        {
            if (length == 0) return string.Empty;
            int hash = length;
            for (int i = start; i < start + length; i++)
                hash = unchecked(hash * 31 + text[i]);
            string cached;
            if (names.TryGetValue(hash, out cached))
            {
                if (cached.Length == length && string.CompareOrdinal(text, start, cached, 0, length) == 0)
                    return cached;
                return text.Substring(start, length);
            }
            var name = text.Substring(start, length);
            if (names.Count < 1024) names.Add(hash, name);
            return name;
        }
    }
}
