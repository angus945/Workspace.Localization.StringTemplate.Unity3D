using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Framework.Localization.Authoring.Unity3D;
using Framework.StringTemplate.Presentation;
using Module.StringTemplate.Styling;

namespace Framework.Localization.Generation.Unity3D
{
    // The worksheet transport is intentionally untyped. This is the single mapping
    // into the template engine's existing definition types, not another compiler.
    internal static class TemplateWorkbookAdmission
    {
        public static FormatDefinition[] ReadFormats(LocalizationTemplateSourceSnapshot source)
        {
            const string sheet = "FormatDefinition";
            IReadOnlyList<IReadOnlyList<string>> rows = source.FormatRows;
            Dictionary<string, int> columns = Headers(rows, sheet,
                "FormatId", "RuleId", "StaticParameters");
            List<FormatDefinition> definitions = new List<FormatDefinition>();
            for (int index = 1; index < rows.Count; index++)
            {
                IReadOnlyList<string> row = rows[index];
                string id = Cell(row, columns["FormatId"]);
                string rule = Cell(row, columns["RuleId"]);
                string parameters = Cell(row, columns["StaticParameters"]);
                if (string.IsNullOrWhiteSpace(id) && string.IsNullOrWhiteSpace(rule) &&
                    string.IsNullOrWhiteSpace(parameters)) continue;
                definitions.Add(new FormatDefinition(id, rule, parameters, sheet, index + 1));
            }
            return definitions.ToArray();
        }

        public static StyleDefinition[] ReadStyles(LocalizationTemplateSourceSnapshot source)
        {
            const string sheet = "StyleDefinition";
            IReadOnlyList<IReadOnlyList<string>> rows = source.StyleRows;
            Dictionary<string, int> columns = Headers(rows, sheet, "StyleId", "Color", "Bold",
                "Italic", "Underline", "Strikethrough", "SizeScale", "ExtraTags");
            List<StyleDefinition> definitions = new List<StyleDefinition>();
            for (int index = 1; index < rows.Count; index++)
            {
                IReadOnlyList<string> row = rows[index];
                string id = Cell(row, columns["StyleId"]);
                string color = Cell(row, columns["Color"]);
                string size = Cell(row, columns["SizeScale"]);
                string extra = Cell(row, columns["ExtraTags"]);
                bool bold = Boolean(Cell(row, columns["Bold"]), sheet, index + 1, "Bold");
                bool italic = Boolean(Cell(row, columns["Italic"]), sheet, index + 1, "Italic");
                bool underline = Boolean(Cell(row, columns["Underline"]), sheet, index + 1, "Underline");
                bool strike = Boolean(Cell(row, columns["Strikethrough"]), sheet, index + 1, "Strikethrough");
                // A blank row with unchecked worksheet checkboxes is not a definition.
                // Preview and other author-only columns are never interpreted as style.
                if (string.IsNullOrWhiteSpace(id) && string.IsNullOrWhiteSpace(color) &&
                    string.IsNullOrWhiteSpace(size) && string.IsNullOrWhiteSpace(extra) &&
                    !bold && !italic && !underline && !strike) continue;
                decimal? scale = null;
                if (!string.IsNullOrEmpty(size))
                {
                    if (!decimal.TryParse(size, NumberStyles.AllowLeadingSign |
                            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value))
                        throw new InvalidDataException(sheet + " row " + (index + 1) +
                            ": SizeScale must be an invariant decimal.");
                    scale = value;
                }
                definitions.Add(new StyleDefinition(id, color, bold, italic, underline, strike,
                    scale, extra, sheet, index + 1));
            }
            return definitions.ToArray();
        }

        private static Dictionary<string, int> Headers(IReadOnlyList<IReadOnlyList<string>> rows,
            string sheet, params string[] required)
        {
            if (rows.Count == 0)
                throw new InvalidDataException(sheet + " has no header.");
            Dictionary<string, int> columns = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int index = 0; index < rows[0].Count; index++)
            {
                string name = rows[0][index];
                if (!string.IsNullOrEmpty(name) && !columns.TryAdd(name, index))
                    throw new InvalidDataException(sheet + " has duplicate header: " + name);
            }
            foreach (string name in required)
                if (!columns.ContainsKey(name))
                    throw new InvalidDataException(sheet + " is missing header: " + name);
            return columns;
        }

        // Google Sheets can omit trailing empty cells. Blank optional values remain
        // empty; absent required IDs are rejected by the engine's definition admission.
        private static string Cell(IReadOnlyList<string> row, int index) =>
            index < row.Count ? row[index] : string.Empty;

        private static bool Boolean(string text, string sheet, int row, string field)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (bool.TryParse(text, out bool value)) return value;
            throw new InvalidDataException(sheet + " row " + row + ": " + field +
                " must be TRUE, FALSE or empty.");
        }
    }
}
