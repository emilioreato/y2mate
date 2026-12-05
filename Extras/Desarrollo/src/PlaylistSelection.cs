using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DescargaLocal
{
    static class PlaylistSelection
    {
        static readonly Regex Entry = new Regex(@"^([0-9]{1,6})(?:\s*[-–]\s*([0-9]{1,6}))?$");

        public static string Parse(string text, out int total)
        {
            var ranges = new List<Tuple<int, int>>();
            foreach (var value in text.Split(','))
            {
                var match = Entry.Match(value.Trim());
                if (!match.Success)
                    throw new ArgumentException("Escribe posiciones de YouTube como 1-5, 9. Usa comas para separarlas.");
                int first = int.Parse(match.Groups[1].Value);
                int last = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : first;
                if (first < 1 || last < first)
                    throw new ArgumentException("Los números empiezan en 1 y el último de cada tramo debe ser mayor o igual al primero.");
                ranges.Add(Tuple.Create(first, last));
            }
            var combined = new List<Tuple<int, int>>();
            foreach (var range in ranges.OrderBy(range => range.Item1))
            {
                if (combined.Count == 0 || range.Item1 > combined[combined.Count - 1].Item2 + 1)
                    combined.Add(range);
                else
                {
                    var previous = combined[combined.Count - 1];
                    combined[combined.Count - 1] = Tuple.Create(previous.Item1, Math.Max(previous.Item2, range.Item2));
                }
            }
            total = combined.Sum(range => range.Item2 - range.Item1 + 1);
            return string.Join(",", combined.Select(range => range.Item1 == range.Item2 ? range.Item1.ToString() : range.Item1 + "-" + range.Item2));
        }
    }
}
