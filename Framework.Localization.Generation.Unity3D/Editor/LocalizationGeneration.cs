using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Framework.Localization.Authoring.Unity3D;
using Framework.StringTemplate.Presentation;
using Module.StringTemplate.Styling;
using Module.Verification.Diagnostics;

namespace Framework.Localization.Generation.Unity3D
{
    /// <summary>
    /// Synchronous offline generation. Compile once per declared locale and render
    /// every requested key. No caller can obtain a partial successful batch.
    /// </summary>
    public static class LocalizationGeneration
    {
        private const string Contract = "localization-string-template-generation-v1";

        public static LocalizationGenerationBatch Generate(LocalizationCatalogContext context,
            string admittedInputFingerprint,
            IEnumerable<LocalizedTemplateBinding> templates,
            IEnumerable<LocalizedNameTableBinding> names,
            IEnumerable<StaticLocalizationRequest> requests)
        {
            if (string.IsNullOrWhiteSpace(admittedInputFingerprint))
                throw new ArgumentException("The admitted external snapshot fingerprint is required.",
                    nameof(admittedInputFingerprint));
            LocalizedTemplateBinding[] templateList = OrderedUnique(templates,
                item => item.TemplateId, "template");
            LocalizedNameTableBinding[] nameList = OrderedUnique(names,
                item => item.TableId, "name table");
            StaticLocalizationRequest[] requestList = OrderedUnique(requests,
                item => item.Key, "generated key");

            LocalizationTemplateSourceSnapshot source = LocalizationTemplateSources.Load(context);
            string[] locales = new[] { context.SourceLocale }.Concat(context.GeneratedLocales).ToArray();
            FormatDefinition[] formats = TemplateWorkbookAdmission.ReadFormats(source);
            StyleDefinition[] styles = TemplateWorkbookAdmission.ReadStyles(source);
            ConverterRegistry converters = ConverterRegistry.CreateDefault();
            List<LocalizedGenerationOutput> outputs = new List<LocalizedGenerationOutput>();

            foreach (string locale in locales)
            {
                TemplateDefinition[] localizedTemplates = templateList.Select(binding =>
                    new TemplateDefinition(binding.TemplateId,
                        source.RequireAuthoredText(binding.TextKey, locale),
                        sourceId: binding.TextKey, components: binding.Components)).ToArray();
                NameTable[] nameTables = nameList.Select(binding => new NameTable(binding.TableId,
                    binding.TextKeys.Select(cell => new KeyValuePair<string, string>(cell.Key,
                        source.RequireAuthoredText(cell.Value, locale))))).ToArray();
                PresentationContext displayContext = new PresentationContext(nameTables);
                PresentationCompilationResult compiled = PresentationCompiler.Compile(
                    localizedTemplates, formats, styles, converters);
                if (!compiled.IsSuccess)
                    throw Rejected(locale, "compile", compiled.Diagnostics);

                foreach (StaticLocalizationRequest request in requestList)
                {
                    PresentationRenderResult rendered = PresentationRenderer.Render(
                        compiled.Library, request.TemplateId, request.Parameters, displayContext);
                    if (!rendered.IsSuccess)
                        throw Rejected(locale, "render " + request.Key, rendered.Diagnostics);
                    outputs.Add(new LocalizedGenerationOutput(request.Key, locale, rendered));
                }
            }

            // The generator does not perform gameplay admission or read external state.
            // This fingerprint binds the actual declared mapping and parameter values as
            // well as the caller's accepted gameplay snapshot identity.
            string fingerprint = Hash(writer =>
            {
                writer.Write(Contract);
                writer.Write(source.Fingerprint);
                writer.Write(admittedInputFingerprint);
                writer.Write(templateList.Length);
                foreach (LocalizedTemplateBinding template in templateList)
                {
                    writer.Write(template.TemplateId);
                    writer.Write(template.TextKey);
                    writer.Write(template.Components.Count);
                    foreach (TemplateComponentBinding component in template.Components
                        .OrderBy(item => item.Alias, StringComparer.Ordinal))
                    {
                        writer.Write(component.Alias);
                        writer.Write(component.TemplateId);
                        WriteMapping(writer, component.ParameterBindings);
                    }
                }
                writer.Write(nameList.Length);
                foreach (LocalizedNameTableBinding table in nameList)
                {
                    writer.Write(table.TableId);
                    WriteMapping(writer, table.TextKeys);
                }
                writer.Write(requestList.Length);
                foreach (StaticLocalizationRequest request in requestList)
                {
                    writer.Write(request.Key);
                    writer.Write(request.TemplateId);
                    writer.Write(request.Parameters.Values.Count);
                    foreach (KeyValuePair<string, PresentationValue> cell in request.Parameters.Values
                        .OrderBy(item => item.Key, StringComparer.Ordinal))
                    {
                        writer.Write(cell.Key);
                        writer.Write((int)cell.Value.Kind);
                        switch (cell.Value.Kind)
                        {
                            case PresentationValueKind.Integer: writer.Write(cell.Value.AsInteger()); break;
                            case PresentationValueKind.Decimal: writer.Write(cell.Value.AsDecimal()); break;
                            case PresentationValueKind.Text: writer.Write(cell.Value.AsText()); break;
                            default: throw new InvalidOperationException("Unknown presentation value kind.");
                        }
                    }
                }
            });
            return new LocalizationGenerationBatch(source, fingerprint, locales, outputs);
        }

        private static T[] OrderedUnique<T>(IEnumerable<T> values, Func<T, string> key, string role)
            where T : class
        {
            T[] list = (values ?? throw new ArgumentNullException(nameof(values))).ToArray();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (T value in list)
                if (value == null || !seen.Add(key(value)))
                    throw new InvalidDataException("Null or duplicate " + role + ".");
            return list.OrderBy(key, StringComparer.Ordinal).ToArray();
        }

        private static InvalidDataException Rejected(string locale, string stage,
            IReadOnlyList<Diagnostic> diagnostics)
        {
            return new InvalidDataException("Localization " + stage + " rejected (" + locale + "): " +
                string.Join("; ", diagnostics.Select(diagnostic =>
                    diagnostic.Code + " " + diagnostic.Message + " [" +
                    string.Join(", ", diagnostic.Properties.OrderBy(item => item.Key, StringComparer.Ordinal)
                        .Select(item => item.Key + "=" + item.Value)) + "]")));
        }

        private static void WriteMapping(BinaryWriter writer, IReadOnlyDictionary<string, string> mapping)
        {
            writer.Write(mapping.Count);
            foreach (KeyValuePair<string, string> cell in mapping.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                writer.Write(cell.Key);
                writer.Write(cell.Value);
            }
        }

        internal static string Hash(Action<BinaryWriter> write)
        {
            using (MemoryStream bytes = new MemoryStream())
            {
                using (BinaryWriter writer = new BinaryWriter(bytes, new UTF8Encoding(false, true), true))
                    write(writer);
                using (SHA256 hash = SHA256.Create())
                    return BitConverter.ToString(hash.ComputeHash(bytes.ToArray())).Replace("-", string.Empty);
            }
        }
    }
}
