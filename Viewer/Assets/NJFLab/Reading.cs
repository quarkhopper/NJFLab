using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.UIElements.Experimental;

namespace NJFLab.Viewer
{
    /// <summary>
    /// A page to read, made from a text in Markdown: headings, paragraphs, lists, tables, links and pictures. The sections are on the left, to go to
    /// one and to see where you are. It knows nothing about what's in the text.
    /// </summary>
    public sealed class Reading : VisualElement
    {
        readonly ScrollView sections = new() { name = "sections" }, page = new() { name = "page" };
        readonly VisualElement paper = new() { name = "paper" };
        readonly List<(VisualElement Head, Button Link)> heads = new();

        /// <param name="folder">Where its pictures are.</param>
        /// <param name="buttons">What's above the sections, like Close.</param>
        public Reading(string text, string folder, params Button[] buttons)
        {
            AddToClassList("reading");
            var left = new VisualElement { name = "contents" };
            foreach (var b in buttons) left.Add(b);
            left.Add(sections);
            Add(left);
            Add(page);
            page.Add(paper);

            var blocks = text.Replace("\r", "").Split('\n').ToList();
            int top = blocks.Select(Level).Where(l => l > 0).DefaultIfEmpty(1).Min();
            bool titled = blocks.Count(l => Level(l) == top) == 1; // then that one is the title of all of it, and not a section
            for (int n = 0; n < blocks.Count; n++)
            {
                string line = blocks[n].Trim();
                if (line == "") continue;
                if (Level(line) is > 0 and var level) Head(line[(level + 1)..], level - top, titled);
                else if (Regex.Match(line, @"^!\[(.*)\]\(([^()]+)\)$") is { Success: true } picture) Picture(Path.Combine(folder, picture.Groups[2].Value), picture.Groups[1].Value);
                else if (Regex.Match(line, @"^(-|\d+\.) (.*)") is { Success: true } item) Item(item.Groups[1].Value == "-" ? "\u2022" : item.Groups[1].Value, item.Groups[2].Value);
                else if (line[0] == '|')
                {
                    var rows = blocks.Skip(n).TakeWhile(l => l.StartsWith("|", StringComparison.Ordinal)).ToList();
                    Table(rows);
                    n += rows.Count - 1;
                }
                else paper.Add(Words(line, "text"));
            }
            page.verticalScroller.valueChanged += _ => Mark();
            RegisterCallback<GeometryChangedEvent>(_ => Mark());
        }

        static int Level(string line) => Regex.Match(line, "^(#+) ").Groups[1].Length;

        static Label Words(string text, string kind)
        {
            text = Regex.Replace(text, @"\[([^\[\]]+)\]\((https://[^\s()]+)\)", "<link=\"$2\"><color=#2563b0><u>$1</u></color></link>");
            text = Regex.Replace(text, @"`([^`]+)`", "<color=#8a4b12>$1</color>"); // names of files
            var words = new Label(Regex.Replace(text, @"\*\*(.+?)\*\*", "<b>$1</b>"));
            words.AddToClassList(kind);
            words.RegisterCallback<PointerUpLinkTagEvent>(e => { if (e.linkID.StartsWith("https://", StringComparison.Ordinal)) Application.OpenURL(e.linkID); });
            return words;
        }

        void Head(string text, int deep, bool titled)
        {
            var head = Words(text, $"head{(titled ? deep : deep + 1)}");
            paper.Add(head);
            if (titled && deep == 0) return;
            var link = new Button(() => page.scrollOffset = new Vector2(0, Top(head) - 12)) { text = text };
            link.AddToClassList("section");
            if (deep > (titled ? 1 : 0)) link.AddToClassList("deeper");
            sections.Add(link);
            heads.Add((head, link));
        }

        void Item(string dot, string text)
        {
            var row = new VisualElement();
            row.AddToClassList("item");
            row.Add(Words(dot, "dot"));
            row.Add(Words(text, "text"));
            paper.Add(row);
        }

        void Table(List<string> lines)
        {
            var table = new VisualElement();
            table.AddToClassList("table");
            foreach (string line in lines)
            {
                string[] cells = line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                if (cells.All(c => Regex.IsMatch(c, "^:?-+:?$"))) continue;
                var row = new VisualElement();
                row.AddToClassList(table.childCount == 0 ? "first" : "line");
                for (int n = 0; n < cells.Length; n++)
                {
                    var cell = Words(cells[n], "cell");
                    if (n == 0) cell.AddToClassList("wider");
                    row.Add(cell);
                }
                table.Add(row);
            }
            paper.Add(table);
        }

        void Picture(string file, string caption)
        {
            if (!File.Exists(file)) return;
            var picture = new Texture2D(2, 2);
            picture.LoadImage(File.ReadAllBytes(file), true);
            var image = new Image { image = picture, scaleMode = ScaleMode.ScaleToFit };
            image.style.aspectRatio = new Ratio((float)picture.width / picture.height);
            paper.Add(image);
            if (caption != "") paper.Add(Words(caption, "caption"));
        }

        float Top(VisualElement of) => of.worldBound.y - paper.worldBound.y;

        /// <summary>Shows which section is being read.</summary>
        void Mark()
        {
            int now = Math.Max(0, heads.FindLastIndex(h => Top(h.Head) <= page.scrollOffset.y + 40));
            if (page.verticalScroller.highValue > 0 && page.scrollOffset.y >= page.verticalScroller.highValue - 1) now = heads.Count - 1; // the last one can be too short to get to the top
            for (int n = 0; n < heads.Count; n++) heads[n].Link.EnableInClassList("here", n == now);
        }
    }
}
