using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Framework.Localization.Authoring.Unity3D;
using Framework.StringTemplate.Presentation;
using Module.StringTemplate.Styling;
using Module.StringTemplate.Rendering;
using Module.Verification.Diagnostics;

namespace Framework.Localization.Generation.Unity3D
{
    /// <summary>
    /// Synchronous offline generation. Compile once per declared locale and render
    /// every requested key. No caller can obtain a partial successful batch.
    /// </summary>
    public static class LocalizationGeneration
    {
        private const string Contract = "localization-string-template-generation-v3";

        public static LocalizationGenerationBatch Generate(LocalizationCatalogContext context,
            string admittedInputFingerprint,
            IEnumerable<LocalizedTemplateBinding> templates,
            IEnumerable<LocalizedNameTableBinding> names,
            IEnumerable<StaticLocalizationRequest> requests, string untranslatedLabel)
        {
            if (string.IsNullOrWhiteSpace(admittedInputFingerprint))
                throw new ArgumentException("The admitted external snapshot fingerprint is required.",
                    nameof(admittedInputFingerprint));
            if (string.IsNullOrWhiteSpace(untranslatedLabel))
                throw new ArgumentException("An explicit untranslated label is required.", nameof(untranslatedLabel));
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

            Dictionary<string, LocalizedTemplateBinding> byTemplate =
                templateList.ToDictionary(binding => binding.TemplateId, StringComparer.Ordinal);
            Dictionary<string, CanonicalTerm> byKey =
                source.AuthoredTerms.ToDictionary(term => term.Key, StringComparer.Ordinal);
            foreach (string locale in locales)
            {
                Dictionary<string, string> missingTemplates = new Dictionary<string, string>(StringComparer.Ordinal);
                List<TemplateDefinition> localizedTemplates = new List<TemplateDefinition>();
                foreach (LocalizedTemplateBinding binding in templateList)
                {
                    string text = ExactText(source, byKey, binding.TextKey, locale);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        missingTemplates.Add(binding.TemplateId, binding.TextKey);
                        // The authored source is used ONLY to validate the template and its
                        // parameter/component graph. Its rendered text is never published.
                        text = source.RequireAuthoredText(binding.TextKey, source.Context.SourceLocale);
                    }
                    localizedTemplates.Add(new TemplateDefinition(binding.TemplateId, ApplyReferenceStyles(text, binding),
                        sourceId: binding.TextKey, components: binding.Components));
                }

                // A missing composite leaf cannot satisfy the exact per-locale component
                // binding schema as a literal child. Validate the real graph above and
                // emit one explicit literal diagnostic for the affected root instead.
                Dictionary<string, string> markers = new Dictionary<string, string>(StringComparer.Ordinal);
                HashSet<string> usedIds = new HashSet<string>(byTemplate.Keys, StringComparer.Ordinal);
                int markerIndex = 0;
                foreach (string root in requestList.Select(request => request.TemplateId).Distinct(StringComparer.Ordinal))
                {
                    SortedSet<string> missing = new SortedSet<string>(StringComparer.Ordinal);
                    HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
                    Stack<string> pending = new Stack<string>();
                    pending.Push(root);
                    while (pending.Count != 0)
                    {
                        string id = pending.Pop();
                        if (!visited.Add(id) || !byTemplate.TryGetValue(id, out LocalizedTemplateBinding binding))
                            continue; // Unknown child/root is rejected by compile/render.
                        if (missingTemplates.TryGetValue(id, out string key)) missing.Add(key);
                        foreach (TemplateComponentBinding component in binding.Components)
                            pending.Push(component.TemplateId);
                    }
                    if (missing.Count == 0) continue;
                    string markerId;
                    do { markerId = "Localization.Untranslated." + (markerIndex++).ToString(System.Globalization.CultureInfo.InvariantCulture); }
                    while (!usedIds.Add(markerId));
                    string marker = string.Join(" ", missing.Select(key => MissingText(untranslatedLabel, key)));
                    localizedTemplates.Add(new TemplateDefinition(markerId,
                        marker.Replace("{", "{{").Replace("}", "}}"), sourceId: markerId));
                    markers.Add(root, markerId);
                }

                NameTable[] nameTables = nameList.Select(binding => new NameTable(binding.TableId,
                    binding.TextKeys.Select(cell => new KeyValuePair<string, string>(cell.Key,
                        LocalizedText(source, byKey, cell.Value, locale, untranslatedLabel))))).ToArray();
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
                    if (markers.TryGetValue(request.TemplateId, out string markerId))
                    {
                        rendered = PresentationRenderer.Render(compiled.Library, markerId, request.Parameters, displayContext);
                        if (!rendered.IsSuccess)
                            throw Rejected(locale, "untranslated marker " + request.Key, rendered.Diagnostics);
                    }
                    outputs.Add(new LocalizedGenerationOutput(request.Key, locale, rendered));
                }
            }

            // The generator does not perform gameplay admission or read external state.
            // This fingerprint binds the actual declared mapping and parameter values as
            // well as the caller's accepted gameplay snapshot identity.
            string fingerprint = Hash(writer =>
            {
                writer.Write(Contract);
                writer.Write(untranslatedLabel);
                writer.Write(source.Fingerprint);
                writer.Write(admittedInputFingerprint);
                writer.Write(templateList.Length);
                foreach (LocalizedTemplateBinding template in templateList)
                {
                    writer.Write(template.TemplateId);
                    writer.Write(template.TextKey);
                    WriteMapping(writer, template.ReferenceStyles);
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

        private static string ApplyReferenceStyles(string source, LocalizedTemplateBinding binding)
        {
            if (binding.ReferenceStyles.Count == 0) return source;
            TemplateDocument parsed = TemplateParser.Parse(source);
            if (!parsed.IsValid) return source; // The normal compiler reports the authored error.
            StringBuilder styled = new StringBuilder(source);
            for (int index = parsed.References.Count - 1; index >= 0; index--)
            {
                ReferenceSegment reference = parsed.References[index];
                if (reference.StyleId != null ||
                    !binding.ReferenceStyles.TryGetValue(reference.ReferenceId, out string styleId))
                    continue;
                styled.Insert(reference.Span.Offset + reference.Span.Length - 1, "|" + styleId);
            }
            return styled.ToString();
        }

        /// <summary>Resolve literal author text for a product name or fixed text. A missing
        /// translation value is a visible terminal diagnostic, not source-locale fallback.
        /// Missing identities, invalid source text, and unconfigured locales remain errors.</summary>
        public static string ResolveLocalizedText(LocalizationTemplateSourceSnapshot source,
            string key, string locale, string untranslatedLabel)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (string.IsNullOrWhiteSpace(untranslatedLabel))
                throw new ArgumentException("An explicit untranslated label is required.", nameof(untranslatedLabel));
            return LocalizedText(source, source.AuthoredTerms.ToDictionary(term => term.Key, StringComparer.Ordinal),
                key, locale, untranslatedLabel);
        }

        private static string ExactText(LocalizationTemplateSourceSnapshot source,
            IReadOnlyDictionary<string, CanonicalTerm> byKey, string key, string locale)
        {
            if (!byKey.TryGetValue(key, out CanonicalTerm term))
                throw new InvalidDataException("Required authored text key is missing: " + key);
            if (locale == source.Context.SourceLocale)
                return source.RequireAuthoredText(key, locale);
            if (locale == null || !source.Context.GeneratedLocales.Contains(locale, StringComparer.Ordinal))
                throw new InvalidDataException("Locale is not configured for template text: " + locale);
            return term.Translations.TryGetValue(locale, out string text) ? text : string.Empty;
        }

        private static string LocalizedText(LocalizationTemplateSourceSnapshot source,
            IReadOnlyDictionary<string, CanonicalTerm> byKey, string key, string locale, string label)
        {
            string text = ExactText(source, byKey, key, locale);
            return string.IsNullOrWhiteSpace(text) ? MissingText(label, key) : text;
        }

        private static string MissingText(string label, string key) => label + " [" + key + "]";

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
