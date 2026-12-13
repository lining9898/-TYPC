using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;

namespace CadDrawingNumber
{
    internal sealed class SectionLabel
    {
        private const string Number = @"[0-9]+(?:\.[0-9]+)?";
        private static readonly Regex Label = new Regex(
            @"^(?:(?<id>[A-Za-z]{1,8}[-_]?[0-9]+[A-Za-z]?)(?:\s*\(\s*(?<spans>[0-9]+)\s*(?<ends>[AaBb]?)\s*\)\s*|\s+))?" +
            @"(?<width>" + Number + @")\s*[xX×*]\s*(?<height>" + Number + @")\s*(?:mm|毫米)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal DrawingSource? Source;
        internal string Id = string.Empty;
        internal int SpanCount;
        internal string EndCode = string.Empty;
        internal decimal Width;
        internal decimal Height;
        internal double X;
        internal double Y;
        internal double AnchorX;
        internal double AnchorY;
        internal double AnchorDirectionX;
        internal double AnchorDirectionY;
        internal double TextHeight;
        internal double AxisX = 1;
        internal double AxisY;
        internal bool HasExplicitLeader;
        internal Extents3d? Bounds;
        internal AnnotationBox? TextRegion;

        internal static SectionLabel? ReadAnnotation(string content, double x, double y, double height)
        {
            var label = Read(content, x, y, height);
            if (label != null)
                return label;

            // A multiline callout can start with the section alone or with the beam ID on its own line.
            var lines = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 2)
                return null;
            var first = Read(lines[0], x, y, height) ??
                Read(lines[0].Trim() + " " + lines[1].Trim(), x, y, height);
            if (first != null)
                return first;
            // On an otherwise multiline callout, a single standalone size can
            // appear below the reinforcing-bar text. Refuse conflicting sizes.
            SectionLabel? size = null;
            foreach (string line in lines)
            {
                var candidate = Read(line, x, y, height);
                if (candidate == null || candidate.Id.Length != 0)
                    continue;
                if (size != null)
                    return null;
                size = candidate;
            }
            return size;
        }

        internal string Size
        {
            get
            {
                return Width.ToString("0.############################", CultureInfo.InvariantCulture) + "x" +
                    Height.ToString("0.############################", CultureInfo.InvariantCulture);
            }
        }

        internal static SectionLabel? Read(string content, double x, double y, double textHeight)
        {
            var normalized = (content ?? "").Normalize(NormalizationForm.FormKC).Trim();
            var match = Label.Match(normalized);
            decimal width;
            decimal height;
            if (!match.Success ||
                !decimal.TryParse(match.Groups["width"].Value, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out width) ||
                !decimal.TryParse(match.Groups["height"].Value, NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out height) ||
                width <= 0 || height <= 0)
            {
                return null;
            }
            return new SectionLabel
            {
                Id = match.Groups["id"].Value.ToUpperInvariant(),
                SpanCount = int.TryParse(match.Groups["spans"].Value, out int spans) ? spans : 0,
                EndCode = match.Groups["ends"].Value.ToUpperInvariant(),
                Width = width,
                Height = height,
                X = x,
                Y = y,
                AnchorX = x,
                AnchorY = y,
                TextHeight = textHeight
            };
        }
    }

}
