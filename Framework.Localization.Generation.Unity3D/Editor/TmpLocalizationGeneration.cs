using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Framework.Localization.Authoring.Unity3D;
using Framework.StringTemplate.Presentation;
using Module.StringTemplate.Styling;

namespace Framework.Localization.Generation.Unity3D
{
    /// <summary>Terminal TMP source and corresponding reference coordinates for one locale.
    /// Coordinates are UTF-16 indices, not glyph indices or TMP character indices.</summary>
    public sealed class TmpLocalizedOutput
    {
        public string Key { get; }
        public string Locale { get; }
        public string PlainText { get; }
        public string Markup { get; }
        public IReadOnlyList<int> PlainToMarkupOffsets { get; }
        public IReadOnlyList<PresentationReferenceOccurrence> Occurrences { get; }

        internal TmpLocalizedOutput(LocalizedGenerationOutput output, string markup, int[] offsets)
        {
            Key = output.Key;
            Locale = output.Locale;
            PlainText = output.Rendered.StyledText.Text;
            Markup = markup;
            PlainToMarkupOffsets = Array.AsReadOnly(offsets);
            Occurrences = output.Rendered.Occurrences;
        }
    }

    /// <summary>One matched publication plan and its terminal metadata. Nothing has been
    /// written to native assets. The target must still verify current inputs and ownership.</summary>
    public sealed class TmpGeneratedPublicationCandidate
    {
        public GeneratedLocalizationPublicationPlan Plan { get; }
        public string GenerationFingerprint { get; }
        public IReadOnlyList<TmpLocalizedOutput> Outputs { get; }

        internal TmpGeneratedPublicationCandidate(GeneratedLocalizationPublicationPlan plan,
            string generationFingerprint, TmpLocalizedOutput[] outputs)
        {
            Plan = plan;
            GenerationFingerprint = generationFingerprint;
            Outputs = Array.AsReadOnly(outputs);
        }
    }

    public static class TmpLocalizationGeneration
    {
        /// <summary>Serialize every successful render, bind text and metadata to one
        /// generation fingerprint, and use the existing source-aware FW3 admission.
        /// Any failure prevents the entire candidate from being returned.</summary>
        public static TmpGeneratedPublicationCandidate PreparePublication(
            LocalizationGenerationBatch batch, IReadOnlyCollection<string> previouslyOwnedKeys)
        {
            if (batch == null) throw new ArgumentNullException(nameof(batch));
            if (previouslyOwnedKeys == null) throw new ArgumentNullException(nameof(previouslyOwnedKeys));

            TmpLocalizedOutput[] outputs = batch.Outputs.Select(Serialize).ToArray();
            string fingerprint = LocalizationGeneration.Hash(writer =>
            {
                writer.Write("localization-tmp-terminal-v1");
                writer.Write(batch.InputFingerprint);
                writer.Write(outputs.Length);
                foreach (TmpLocalizedOutput output in outputs)
                {
                    writer.Write(output.Key);
                    writer.Write(output.Locale);
                    writer.Write(output.PlainText);
                    writer.Write(output.Markup);
                    writer.Write(output.PlainToMarkupOffsets.Count);
                    foreach (int offset in output.PlainToMarkupOffsets) writer.Write(offset);
                    writer.Write(output.Occurrences.Count);
                    foreach (PresentationReferenceOccurrence occurrence in output.Occurrences)
                    {
                        writer.Write(occurrence.SourceTemplateId);
                        writer.Write(occurrence.ComponentPath);
                        writer.Write(occurrence.ParameterId);
                        writer.Write(occurrence.EffectiveFormatId);
                        writer.Write(occurrence.ReferenceId);
                        writer.Write(occurrence.SourceSpan.Offset);
                        writer.Write(occurrence.SourceSpan.Length);
                        writer.Write(occurrence.OutputOffset);
                        writer.Write(occurrence.OutputLength);
                    }
                }
            });

            GeneratedLocalizationTerm[] terms = outputs.GroupBy(output => output.Key, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new GeneratedLocalizationTerm(group.Key, group.Select(output =>
                    new KeyValuePair<string, string>(output.Locale, output.Markup)))).ToArray();
            GeneratedLocalizationPublicationPlan plan = LocalizationTemplateSources.PrepareGeneratedPublication(
                batch.Source, fingerprint, terms, previouslyOwnedKeys);
            return new TmpGeneratedPublicationCandidate(plan, fingerprint, outputs);
        }

        private static TmpLocalizedOutput Serialize(LocalizedGenerationOutput output)
        {
            StyledText text = output.Rendered.StyledText;
            // Text is already terminal. Only the admitted style can create markup.
            // Reject NUL and a style boundary inside a surrogate pair: neither can be
            // represented as a faithful TMP source with the advertised coordinates.
            if (text.Text.IndexOf('\0') >= 0)
                throw new InvalidDataException("TMP terminal text contains NUL: " + output.Key);

            StringBuilder markup = new StringBuilder(text.Text.Length);
            int[] offsets = new int[text.Text.Length];
            int cursor = 0;
            foreach (StyleRun run in text.StyleRuns)
            {
                int end = run.Offset + run.Length;
                RequireCharacterBoundary(text.Text, run.Offset);
                RequireCharacterBoundary(text.Text, end);
                AppendLiteral(markup, text.Text, cursor, run.Offset, offsets);
                Stack<string> closing = new Stack<string>();
                CompiledStyle style = run.Style;
                if (style.Color != null) Open("color", style.Color);
                if (style.SizeScale.HasValue)
                    Open("size", Number(style.SizeScale.Value * 100m) + "%");
                if (style.CharacterSpacingEm.HasValue)
                    Open("cspace", Number(style.CharacterSpacingEm.Value) + "em");
                if (style.Bold) Open("b");
                if (style.Italic) Open("i");
                if (style.Underline) Open("u");
                if (style.Strikethrough) Open("s");
                AppendLiteral(markup, text.Text, run.Offset, end, offsets);
                while (closing.Count > 0) markup.Append("</").Append(closing.Pop()).Append('>');
                cursor = end;

                void Open(string tag, string value = null)
                {
                    markup.Append('<').Append(tag);
                    if (value != null) markup.Append('=').Append(value);
                    markup.Append('>');
                    closing.Push(tag);
                }
            }
            AppendLiteral(markup, text.Text, cursor, text.Text.Length, offsets);
            return new TmpLocalizedOutput(output, markup.ToString(), offsets);
        }

        private static void RequireCharacterBoundary(string text, int index)
        {
            if (index > 0 && index < text.Length &&
                char.IsHighSurrogate(text[index - 1]) && char.IsLowSurrogate(text[index]))
                throw new InvalidDataException("A TMP style boundary splits a UTF-16 surrogate pair.");
        }

        private static string Number(decimal value) =>
            value.ToString(CultureInfo.InvariantCulture);

        private static void AppendLiteral(StringBuilder markup, string text, int start, int end, int[] offsets)
        {
            for (int index = start; index < end; index++)
            {
                char character = text[index];
                // Isolate literal tag openers and escape-sequence openers so that
                // neither authored markup nor a backslash escape becomes a command.
                bool isolate = character == '<' || character == '\\';
                if (isolate) markup.Append("<noparse>");
                offsets[index] = markup.Length;
                markup.Append(character);
                if (isolate) markup.Append("</noparse>");
            }
        }
    }
}
