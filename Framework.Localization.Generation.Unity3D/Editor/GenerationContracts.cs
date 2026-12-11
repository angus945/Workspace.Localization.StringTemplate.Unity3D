using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Framework.Localization.Authoring.Unity3D;
using Framework.StringTemplate.Presentation;

namespace Framework.Localization.Generation.Unity3D
{
    /// <summary>Explicit association of an engine template identity with an authored text key.
    /// Composite aliases and bindings use the engine's existing contract.</summary>
    public sealed class LocalizedTemplateBinding
    {
        public string TemplateId { get; }
        public string TextKey { get; }
        public IReadOnlyList<TemplateComponentBinding> Components { get; }
        /// <summary>Exact unstyled scalar reference ID to product-selected StyleId.
        /// Authored explicit styles take precedence; no value or format is re-evaluated.</summary>
        public IReadOnlyDictionary<string, string> ReferenceStyles { get; }

        public LocalizedTemplateBinding(string templateId, string textKey,
            IEnumerable<TemplateComponentBinding> components = null,
            IReadOnlyDictionary<string, string> referenceStyles = null)
        {
            if (string.IsNullOrWhiteSpace(templateId) || string.IsNullOrWhiteSpace(textKey))
                throw new ArgumentException("Template identity and authored text key are required.");
            TemplateId = templateId;
            TextKey = textKey;
            Components = Array.AsReadOnly((components ??
                Array.Empty<TemplateComponentBinding>()).ToArray());
            if (Components.Any(component => component == null))
                throw new ArgumentException("Composite bindings cannot be null.", nameof(components));
            ReferenceStyles = new ReadOnlyDictionary<string, string>(
                (referenceStyles ?? new Dictionary<string, string>()).ToDictionary(
                    item => item.Key, item => item.Value, StringComparer.Ordinal));
        }
    }

    /// <summary>Maps opaque lookup identities to authored text keys, not to display text.
    /// The workflow resolves these keys into the engine's NameTable for each locale.</summary>
    public sealed class LocalizedNameTableBinding
    {
        public string TableId { get; }
        public IReadOnlyDictionary<string, string> TextKeys { get; }

        public LocalizedNameTableBinding(string tableId,
            IEnumerable<KeyValuePair<string, string>> textKeys)
        {
            if (string.IsNullOrWhiteSpace(tableId))
                throw new ArgumentException("Name table identity is required.", nameof(tableId));
            TableId = tableId;
            Dictionary<string, string> copy = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> cell in textKeys ??
                throw new ArgumentNullException(nameof(textKeys)))
            {
                if (string.IsNullOrWhiteSpace(cell.Key) || string.IsNullOrWhiteSpace(cell.Value) ||
                    !copy.TryAdd(cell.Key, cell.Value))
                    throw new ArgumentException("Invalid or duplicate name binding.", nameof(textKeys));
            }
            TextKeys = new ReadOnlyDictionary<string, string>(copy);
        }
    }

    /// <summary>One static output identity and its already-admitted typed parameters.
    /// Gameplay admission and parameter meaning belong to the caller.</summary>
    public sealed class StaticLocalizationRequest
    {
        public string Key { get; }
        public string TemplateId { get; }
        public ParameterValues Parameters { get; }

        public StaticLocalizationRequest(string key, string templateId, ParameterValues parameters)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(templateId))
                throw new ArgumentException("Output key and template identity are required.");
            Key = key;
            TemplateId = templateId;
            Parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
        }
    }

    /// <summary>One successful locale-specific result; ranges are still engine UTF-16 ranges.</summary>
    public sealed class LocalizedGenerationOutput
    {
        public string Key { get; }
        public string Locale { get; }
        public PresentationRenderResult Rendered { get; }

        internal LocalizedGenerationOutput(string key, string locale, PresentationRenderResult rendered)
        {
            Key = key;
            Locale = locale;
            Rendered = rendered;
        }
    }

    /// <summary>A complete detached render batch. No partially successful batch is returned.
    /// It is not a persisted asset or a publication receipt.</summary>
    public sealed class LocalizationGenerationBatch
    {
        public LocalizationTemplateSourceSnapshot Source { get; }
        public string InputFingerprint { get; }
        public IReadOnlyList<string> Locales { get; }
        public IReadOnlyList<LocalizedGenerationOutput> Outputs { get; }

        internal LocalizationGenerationBatch(LocalizationTemplateSourceSnapshot source,
            string inputFingerprint, string[] locales, List<LocalizedGenerationOutput> outputs)
        {
            Source = source;
            InputFingerprint = inputFingerprint;
            Locales = Array.AsReadOnly(locales);
            Outputs = outputs.AsReadOnly();
        }
    }
}
