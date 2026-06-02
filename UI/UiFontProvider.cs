using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace CadPlugins.UI
{
    internal static class UiFontProvider
    {
        private static readonly string[] PreferredFamilies =
        {
            "Microsoft YaHei UI",
            "Microsoft YaHei",
            "Segoe UI"
        };

        private static readonly string ResolvedFamilyName = ResolveFamilyName();

        public static Font CreateFont(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font(ResolvedFamilyName, size, style, GraphicsUnit.Point, 134);
        }

        public static Font NormalizeFont(Font source)
        {
            if (source == null)
            {
                return CreateFont(9F);
            }

            if (source.FontFamily.Name == ResolvedFamilyName)
            {
                return source;
            }

            return new Font(ResolvedFamilyName, source.Size, source.Style, source.Unit, source.GdiCharSet, source.GdiVerticalFont);
        }

        public static void ApplyNormalizedFonts(Control root)
        {
            if (root == null)
            {
                return;
            }

            root.Font = NormalizeFont(root.Font);
            foreach (Control child in root.Controls)
            {
                ApplyNormalizedFonts(child);
            }
        }

        private static string ResolveFamilyName()
        {
            var installedFamilies = new InstalledFontCollection().Families
                .Select(f => f.Name)
                .ToHashSet();

            return PreferredFamilies.FirstOrDefault(installedFamilies.Contains) ?? "Segoe UI";
        }
    }
}
