using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Framework.Localization.Authoring.Unity3D;

namespace Framework.Localization.Generation.Unity3D
{
    /// <summary>
    /// Detached input for static localization generation. Current canonical terms
    /// and one complete downloaded Format/Style workbook are combined without
    /// duplicating the canonical text authority.
    /// </summary>
    public sealed class LocalizationTemplateSourceSnapshot
    {
        public LocalizationCatalogContext Context { get; }
        public string AuthoringFingerprint { get; }
        public IReadOnlyList<CanonicalTerm> AuthoredTerms { get; }
        internal StringTemplateSource Source { get; }
        internal StringTemplateSource.Workbook Workbook { get; }
        public string WorkbookFingerprint => Workbook.Fingerprint;
        public string Fingerprint { get; }

        private readonly IReadOnlyDictionary<string, CanonicalTerm> termsByKey;

        /// <summary>Exact-locale required template or name text. Missing, obsolete,
        /// untranslated and unconfigured locale inputs are not silently substituted.</summary>
        public string RequireAuthoredText(string key, string locale)
        {
            if (string.IsNullOrWhiteSpace(key) || !termsByKey.TryGetValue(key, out CanonicalTerm term))
                throw new InvalidDataException("Required authored text key is missing: " + key);
            string text;
            if (string.Equals(locale, Context.SourceLocale, StringComparison.Ordinal))
                text = term.SourceText;
            else if (locale == null || !term.Translations.TryGetValue(locale, out text))
                throw new InvalidDataException("Locale is not configured for template text: " + locale);
            if (string.IsNullOrWhiteSpace(text))
                throw new InvalidDataException("Required authored text is untranslated or empty: " +
                    key + " (" + locale + ").");
            return text;
        }

        internal LocalizationTemplateSourceSnapshot(LocalizationCatalogContext context,
            string authoringFingerprint, IReadOnlyList<CanonicalTerm> authoredTerms,
            StringTemplateSource source, StringTemplateSource.Workbook workbook)
        {
            Context = context;
            AuthoringFingerprint = authoringFingerprint;
            AuthoredTerms = authoredTerms;
            termsByKey = authoredTerms.ToDictionary(term => term.Key, StringComparer.Ordinal);
            Source = source;
            Workbook = workbook;
            Fingerprint = Hash(writer =>
            {
                writer.Write("localization-template-source-v1");
                writer.Write(AuthoringFingerprint);
                writer.Write(WorkbookFingerprint);
            });
        }

        internal string BindGenerationFingerprint(string generationInputFingerprint)
        {
            if (string.IsNullOrWhiteSpace(generationInputFingerprint))
                throw new ArgumentException("Admitted generation input fingerprint is required.",
                    nameof(generationInputFingerprint));
            return Hash(writer =>
            {
                writer.Write("localization-template-generation-v1");
                writer.Write(Fingerprint);
                writer.Write(generationInputFingerprint);
            });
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

    public static class LocalizationTemplateSources
    {
        public static LocalizationTemplateSourceSnapshot Load(LocalizationCatalogContext context, StringTemplateSource source)
        {
            (string fingerprint, IReadOnlyList<CanonicalTerm> terms) = CanonicalCsvCatalogBatch.CaptureAuthoringSource(context);
            return new LocalizationTemplateSourceSnapshot(context, fingerprint, terms, source, source.Load());
        }

        /// <summary>
        /// Bind the completed generated candidate to the exact downloaded workbook and
        /// canonical terms that were used. The caller's fingerprint covers admitted
        /// parameters, generator contract and the corresponding terminal metadata.
        /// </summary>
        public static GeneratedLocalizationPublicationPlan PrepareGeneratedPublication(
            LocalizationTemplateSourceSnapshot source, string generationInputFingerprint,
            IReadOnlyCollection<GeneratedLocalizationTerm> terms,
            IReadOnlyCollection<string> previouslyOwnedKeys)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            LocalizationTemplateSourceSnapshot current = Load(source.Context, source.Source);
            if (!string.Equals(current.Fingerprint, source.Fingerprint, StringComparison.Ordinal))
                throw new InvalidOperationException("Template source changed after generation. Generate again.");
            GeneratedLocalizationPublicationPlan plan = CanonicalCsvCatalogBatch.PrepareGeneratedPublication(
                source.Context, source.BindGenerationFingerprint(generationInputFingerprint),
                terms, previouslyOwnedKeys);
            if (!string.Equals(plan.AuthoringFingerprint, source.AuthoringFingerprint, StringComparison.Ordinal))
                throw new InvalidOperationException("Canonical terms changed after generation. Generate again.");
            return plan;
        }

        /// <summary>
        /// Recheck the local source and freshly resolved external generation input
        /// before a native publisher accepts the generated candidate. No remote read
        /// or native mutation is performed by this operation.
        /// </summary>
        public static void RequireCurrentGeneratedPublication(GeneratedLocalizationPublicationPlan plan,
            StringTemplateSource source, string currentGenerationInputFingerprint, IReadOnlyCollection<string> previouslyOwnedKeys)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            LocalizationTemplateSourceSnapshot current = Load(plan.Context, source);
            CanonicalCsvCatalogBatch.RequireCurrentGeneratedPublication(plan,
                current.BindGenerationFingerprint(currentGenerationInputFingerprint), previouslyOwnedKeys);
        }
    }
}
