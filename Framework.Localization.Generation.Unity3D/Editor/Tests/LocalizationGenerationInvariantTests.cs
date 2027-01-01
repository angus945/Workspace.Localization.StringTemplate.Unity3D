using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Framework.Localization.Authoring.Unity3D;
using Framework.StringTemplate.Presentation;
using NUnit.Framework;

namespace Framework.Localization.Generation.Unity3D.Tests
{
    public sealed class LocalizationGenerationInvariantTests
    {
        private string root;
        private StringTemplateSource source;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(LocalizationCsvPathUtility.ProjectRoot, "Temp",
                "LocalizedGeneration-" + Guid.NewGuid().ToString("N"));
            source = new StringTemplateSource("fixture-templates", Path.Combine(root, "Definitions"), () => "fixture-workbook");
            new CanonicalCsvLocalizationSourceAdapter().Export(new LocalizationCsvExportRequest {
                CatalogId = "generation-fixture", SourceLocale = "en", OutputRoot = root
            });
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        [Test]
        public async Task TerminalCandidatePreservesEveryLocaleAndLiteralReferenceCoordinate()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("generation-fixture");
                await PrepareSource(context);
                LocalizationGenerationBatch batch = Generate(context, 2);
                TmpGeneratedPublicationCandidate candidate =
                    TmpLocalizationGeneration.PreparePublication(batch, new[] { "generated/retired" });

                Assert.That(batch.Locales, Is.EqualTo(new[] { "en", "ja-JP" }));
                Assert.That(candidate.Outputs.Count, Is.EqualTo(2));
                Assert.That(candidate.Plan.RetiredKeys, Is.EqualTo(new[] { "generated/retired" }));
                TmpLocalizedOutput english = candidate.Outputs.Single(output => output.Locale == "en");
                TmpLocalizedOutput japanese = candidate.Outputs.Single(output => output.Locale == "ja-JP");
                Assert.That(english.PlainText, Is.EqualTo("😀[A<sprite=1>\\u0041] 2"));
                Assert.That(japanese.PlainText, Is.EqualTo("2/[名前]/[名前]"));

                foreach (TmpLocalizedOutput output in candidate.Outputs)
                {
                    Assert.That(candidate.Plan.Terms.Single().TextByLocale[output.Locale],
                        Is.EqualTo(output.Markup));
                    Assert.That(output.PlainToMarkupOffsets.Count, Is.EqualTo(output.PlainText.Length));
                    for (int index = 0; index < output.PlainText.Length; index++)
                        Assert.That(output.Markup[output.PlainToMarkupOffsets[index]],
                            Is.EqualTo(output.PlainText[index]));
                    Assert.That(output.Markup, Does.Contain("<color=#123456>"));
                    Assert.That(output.Markup, Does.Contain("<size=120.0%>").Or.Contain("<size=120%>"));
                    Assert.That(output.Markup, Does.Contain("</color>"));
                }
                Assert.That(english.Markup, Does.Not.Contain("<sprite=1>"));
                Assert.That(english.Markup, Does.Contain("<noparse><</noparse>sprite=1>"));
                Assert.That(english.Markup, Does.Contain("<noparse>\\</noparse>u0041"));

                PresentationReferenceOccurrence englishName = english.Occurrences.Single(
                    occurrence => occurrence.ParameterId == "NameId");
                Assert.That(englishName.ComponentPath, Is.EqualTo("Part"));
                Assert.That(englishName.OutputOffset, Is.EqualTo(3));
                Assert.That(english.PlainText.Substring(englishName.OutputOffset, englishName.OutputLength),
                    Is.EqualTo("A<sprite=1>\\u0041"));
                PresentationReferenceOccurrence[] repeated = japanese.Occurrences.Where(
                    occurrence => occurrence.ParameterId == "NameId").ToArray();
                Assert.That(repeated.Length, Is.EqualTo(2));
                Assert.That(repeated[0].OutputOffset, Is.LessThan(repeated[1].OutputOffset));
                foreach (PresentationReferenceOccurrence occurrence in repeated)
                    Assert.That(japanese.PlainText.Substring(occurrence.OutputOffset, occurrence.OutputLength),
                        Is.EqualTo("名前"));
                Assert.That(CanonicalCsvCatalogBatch.ReadTerms(context)
                    .Any(term => term.Key == "generated/result"), Is.False);
            }
        }

        [TestCase("name/item")]
        [TestCase("template/root")]
        [TestCase("template/part")]
        public async Task MissingTranslationPublishesExactDiagnosticWithoutChangingAuthorText(string missingKey)
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("generation-fixture");
                await PrepareSource(context,
                    japaneseTemplate: missingKey == "template/root" ? string.Empty : "{Amount:Default}/{Part}/{Part}",
                    japaneseName: missingKey == "name/item" ? string.Empty : "名前",
                    japanesePart: missingKey == "template/part" ? string.Empty : "[{Value:Label}]");
                TmpGeneratedPublicationCandidate candidate = TmpLocalizationGeneration.PreparePublication(
                    Generate(context, 2), Array.Empty<string>());
                Assert.That(candidate.Outputs.Count, Is.EqualTo(2));
                TmpLocalizedOutput japanese = candidate.Outputs.Single(output => output.Locale == "ja-JP");
                string marker = "未翻譯 [" + missingKey + "]";
                Assert.That(japanese.PlainText, missingKey == "name/item"
                    ? Is.EqualTo("2/[" + marker + "]/[" + marker + "]")
                    : Is.EqualTo(marker));
                if (missingKey != "name/item") Assert.That(japanese.Occurrences, Is.Empty);
                Assert.That(candidate.Outputs.Single(output => output.Locale == "en").PlainText,
                    Is.EqualTo("😀[A<sprite=1>\\u0041] 2"));
                Assert.That(CanonicalCsvCatalogBatch.ReadTerms(context).Single(term => term.Key == missingKey)
                    .Translations["ja-JP"], Is.Empty);
            }
        }

        [Test]
        public async Task LateLocaleCompilerFailureStillRejectsWholeBatch()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("generation-fixture");
                await PrepareSource(context, japaneseTemplate: "{Part}/{Amount:MissingFormat}");
                InvalidDataException rejected = Assert.Throws<InvalidDataException>(() => Generate(context, 2));
                Assert.That(rejected.Message, Does.Contain("ja-JP"));
                Assert.That(CanonicalCsvCatalogBatch.ReadTerms(context)
                    .Any(term => term.Key == "generated/result"), Is.False);
            }
        }

        [Test]
        public async Task FingerprintBindsActualAdmittedParametersAndAcceptedWorkbook()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("generation-fixture");
                await PrepareSource(context);
                string[] owned = Array.Empty<string>();
                LocalizationGenerationBatch firstBatch = Generate(context, 2);
                TmpGeneratedPublicationCandidate first =
                    TmpLocalizationGeneration.PreparePublication(firstBatch, owned);
                TmpGeneratedPublicationCandidate equivalent =
                    TmpLocalizationGeneration.PreparePublication(Generate(context, 2, reverseParameters: true), owned);
                Assert.That(first.GenerationFingerprint, Is.EqualTo(equivalent.GenerationFingerprint));
                Assert.That(first.Plan.Fingerprint, Is.EqualTo(equivalent.Plan.Fingerprint));
                Assert.DoesNotThrow(() => LocalizationTemplateSources.RequireCurrentGeneratedPublication(
                    first.Plan, source, equivalent.GenerationFingerprint, owned));

                // The external receipt is unchanged, but an actual typed value differs.
                TmpGeneratedPublicationCandidate changed =
                    TmpLocalizationGeneration.PreparePublication(Generate(context, 3), owned);
                Assert.That(changed.GenerationFingerprint, Is.Not.EqualTo(first.GenerationFingerprint));
                Assert.Throws<InvalidOperationException>(() =>
                    LocalizationTemplateSources.RequireCurrentGeneratedPublication(first.Plan, source,
                        changed.GenerationFingerprint, owned));

                await DownloadWorkbook(color: "#654321");
                Assert.Throws<InvalidOperationException>(() =>
                    TmpLocalizationGeneration.PreparePublication(firstBatch, owned));
            }
        }

        [Test]
        public async Task InvalidTypedWorksheetInputRejectsBeforeAResultExists()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("generation-fixture");
                await PrepareSource(context);
                InvalidDataException error = Assert.ThrowsAsync<InvalidDataException>(() => DownloadWorkbook(bold: "invalid"));
                Assert.DoesNotThrow(() => Generate(context, 2));
                Assert.That(error.Message, Does.Contain("StyleDefinition row 2").And.Contain("Bold"));
            }
        }

        private LocalizationAuthoringSession CreateSession()
        {
            return new LocalizationAuthoringSession(new LocalizationAuthoringConfiguration {
                SelectedCatalogId = "generation-fixture",
                SourceLocale = "en",
                GeneratedLocales = new List<string> { "ja-JP" },
                Catalogs = new List<LocalizationCatalogConfiguration> {
                    new LocalizationCatalogConfiguration {
                        Id = "generation-fixture", DisplayName = "Generation fixture",
                        Enabled = true, SourceBindingId = "csv",
                        OutputRoot = root, MasterTableOutputPath = root + "-master.csv"
                    }
                }
            });
        }

        private async Task PrepareSource(LocalizationCatalogContext context,
            string japaneseTemplate = "{Amount:Default}/{Part}/{Part}", string japaneseName = "名前",
            string japanesePart = "[{Value:Label}]")
        {
            CanonicalBatchDecision[] decisions = {
                Term("template/root", "😀{Part} {Amount:Default}", japaneseTemplate),
                Term("template/part", "[{Value:Label|Accent}]", japanesePart),
                Term("name/item", "A<sprite=1>\\u0041", japaneseName)
            };
            CanonicalCsvCatalogBatch.Commit(CanonicalCsvCatalogBatch.Prepare(context, decisions),
                decision => true);
            await DownloadWorkbook();
        }

        private static CanonicalBatchDecision Term(string key, string en, string ja) =>
            new CanonicalBatchDecision {
                Action = CanonicalBatchAction.AddTermAndBind, ProviderId = "fixture",
                TargetLocator = key, TermKey = key, SourceText = en,
                Translations = new Dictionary<string, string> { { "ja-JP", ja } }
            };

        private async Task DownloadWorkbook(
            string color = "#123456", string bold = "TRUE")
        {
            await source.ConfirmAsync(await source.PreviewAsync(new FixtureWorksheetProvider(color, bold)));
        }

        private LocalizationGenerationBatch Generate(LocalizationCatalogContext context,
            long amount, bool reverseParameters = false)
        {
            LocalizedTemplateBinding[] templates = {
                new LocalizedTemplateBinding("Root", "template/root", new[] {
                    new TemplateComponentBinding("Part", "PartTemplate",
                        new Dictionary<string, string> { { "Value", "NameId" } })
                }),
                new LocalizedTemplateBinding("PartTemplate", "template/part", referenceStyles:
                    new Dictionary<string, string> { { "Value:Label", "Accent" } })
            };
            LocalizedNameTableBinding[] names = {
                new LocalizedNameTableBinding("Labels",
                    new Dictionary<string, string> { { "item", "name/item" } })
            };
            KeyValuePair<string, PresentationValue>[] parameters = {
                new KeyValuePair<string, PresentationValue>("NameId", PresentationValue.FromText("item")),
                new KeyValuePair<string, PresentationValue>("Amount", PresentationValue.FromInteger(amount))
            };
            if (reverseParameters) Array.Reverse(parameters);
            return LocalizationGeneration.Generate(LocalizationTemplateSources.Load(context, source), "admitted-fixture", templates, names,
                new[] { new StaticLocalizationRequest("generated/result", "Root", new ParameterValues(parameters)) }, "未翻譯");
        }

        private sealed class FixtureWorksheetProvider : ILocalizationWorksheetProvider
        {
            private readonly string color;
            private readonly string bold;

            public FixtureWorksheetProvider(string color, string bold)
            {
                this.color = color;
                this.bold = bold;
            }

            public Task<WorksheetSyncResponse> ExecuteAsync(WorksheetSyncRequest request,
                CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Assert.That(request.Operation, Is.EqualTo("ReadWorksheet"));
                Assert.That(request.SpreadsheetAddress, Is.EqualTo("fixture-workbook"));
                string[][] rows;
                if (request.Worksheet == "FormatDefinition")
                    rows = new[] {
                        new[] { "FormatId", "RuleId", "StaticParameters" },
                        new[] { "Default", "Raw", "" },
                        new[] { "Label", "Lookup", "Table=\"Labels\"" }
                    };
                else
                {
                    Assert.That(request.Worksheet, Is.EqualTo("StyleDefinition"));
                    rows = new[] {
                        new[] { "StyleId", "Color", "Bold", "Italic", "Underline",
                            "Strikethrough", "SizeScale", "ExtraTags", "Preview" },
                        new[] { "Accent", color, bold, "FALSE", "FALSE", "FALSE",
                            "1.2", "<cspace=0.1em>", "Not a definition field" },
                        new[] { "", "", "FALSE", "FALSE", "FALSE", "FALSE" }
                    };
                }
                return Task.FromResult(new WorksheetSyncResponse {
                    Succeeded = true, SpreadsheetId = request.SpreadsheetAddress, Worksheet = request.Worksheet,
                    SnapshotHash = request.Worksheet + "-fixture",
                    Rows = rows.Select(row => new WorksheetRow { Cells = row }).ToArray()
                });
            }

            public bool TryParseAddress(string address, out string spreadsheetId)
            {
                spreadsheetId = address;
                return address == "fixture-workbook";
            }
            public string DescribeDiagnostic(string code) => code;
            public bool HasSavedCredentialPath => false;
            public bool SavedCredentialFileExists => false;
            public string EffectiveCredentialSource => "Fixture";
            public string CredentialHelp => string.Empty;
            public string CredentialFileExtension => string.Empty;
            public string CredentialSelectionFingerprint(string manualPath) => "fixture";
            public void RememberCredentialPath(string path) => throw new NotSupportedException();
            public void ClearSavedCredentialPath() => throw new NotSupportedException();
        }
    }
}
