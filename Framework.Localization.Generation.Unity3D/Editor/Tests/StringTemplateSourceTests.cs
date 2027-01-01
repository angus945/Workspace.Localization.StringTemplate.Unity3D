using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Module.Localization.TranslationTables;
using NUnit.Framework;
using Framework.Localization.Authoring.Unity3D;

namespace Framework.Localization.Generation.Unity3D.Tests
{
    public sealed class StringTemplateSourceTests
    {
        private string container;
        private string root;
        private string address;
        private StringTemplateSource book;

        [SetUp]
        public void SetUp()
        {
            container = Path.Combine(LocalizationCsvPathUtility.ProjectRoot, "Temp",
                "Localization-Batch-" + Guid.NewGuid().ToString("N"));
            root = Path.Combine(container, "Catalog");
            address = "template-workbook";
            book = new StringTemplateSource("template-fixture", Path.Combine(container, "Templates"), () => address);
            CanonicalCsvLocalizationSourceAdapter adapter =
                new CanonicalCsvLocalizationSourceAdapter();
            adapter.Export(new LocalizationCsvExportRequest {
                CatalogId = "ui-fixture", SourceLocale = "en", OutputRoot = root
            });
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(container)) Directory.Delete(container, true);
        }

        private async Task<LocalizationTemplateSourceSnapshot> DownloadAsync(LocalizationCatalogContext context,
            ILocalizationWorksheetProvider provider, CancellationToken token = default)
        {
            await book.ConfirmAsync(await book.PreviewAsync(provider, token), token);
            return LocalizationTemplateSources.Load(context, book);
        }

        [Test]
        public async Task TemplateDownloadFreezesAuthoringAndWorksheetRowsWithoutPublication()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("ui-fixture");
                CanonicalCsvCatalogBatch.Commit(CanonicalCsvCatalogBatch.Prepare(context,
                    new[] { Decision(CanonicalBatchAction.AddTermAndBind,
                        "fixture/object", "template/key", "Value {Amount}") }), decision => true);
                string path = Path.Combine(root, "Scripts", "Terms.csv");
                string before = File.ReadAllText(path);
                ILocalizationTableStore store = new CanonicalCsvLocalizationSourceAdapter().CreateTableStore(context);
                string masterInputBefore = store.ComputeFingerprint(context.OutputRoot);
                WorksheetSyncResponse formats = TemplateResponse("FormatDefinition",
                    "format-hash", new[] { "FormatId", "RuleId", "StaticParameters" },
                    new[] { "Value", "Number", "Decimals=2" });
                WorksheetSyncResponse styles = TemplateResponse("StyleDefinition",
                    "style-hash", StyleHeader, new[] { "Emphasis", "#ffffff" });
                TemplateWorksheetProvider provider = new TemplateWorksheetProvider((request, token) =>
                    Task.FromResult(request.Worksheet == "FormatDefinition" ? formats : styles));
                int publications = 0;

                using (LocalizationEditorComposition.BindDownloadedCatalogPublisher("ui-fixture",
                    candidate => publications++))
                {
                    LocalizationTemplateSourceSnapshot first =
                        await DownloadAsync(context, provider);
                    LocalizationTemplateSourceSnapshot second =
                        await DownloadAsync(context, provider);
                    Assert.That(first.Fingerprint, Is.EqualTo(second.Fingerprint));
                    Assert.That(LocalizationTemplateSources.Load(context, book).Fingerprint,
                        Is.EqualTo(first.Fingerprint));
                    Assert.That(File.Exists(book.FilePath), Is.True);
                    Assert.That(first.AuthoringFingerprint,
                        Is.EqualTo(CanonicalCsvCatalogBatch.CaptureAuthoringSource(context).Fingerprint));
                    Assert.That(first.AuthoredTerms.Single().SourceText, Is.EqualTo("Value {Amount}"));
                    Assert.That(first.RequireAuthoredText("template/key", "en"), Is.EqualTo("Value {Amount}"));
                    Assert.Throws<InvalidDataException>(() => first.RequireAuthoredText("template/key", "ja-JP"));
                    Assert.Throws<InvalidDataException>(() => first.RequireAuthoredText("template/key", "EN"));
                    Assert.Throws<InvalidDataException>(() => first.RequireAuthoredText("missing/key", "en"));
                    Assert.That(provider.Worksheets, Is.EqualTo(new[] {
                        "FormatDefinition", "StyleDefinition", "FormatDefinition", "StyleDefinition",
                        "FormatDefinition", "StyleDefinition", "FormatDefinition", "StyleDefinition" }));
                    formats.Rows[1].Cells[2] = "Decimals=3";
                    StringTemplateSource.Candidate reviewed = await book.PreviewAsync(provider);
                    Assert.That(LocalizationTemplateSources.Load(context, book).Fingerprint, Is.EqualTo(first.Fingerprint));
                    formats.Rows[1].Cells[0] = "Different";
                    Assert.ThrowsAsync<InvalidOperationException>(() => book.ConfirmAsync(reviewed));
                    Assert.That(LocalizationTemplateSources.Load(context, book).Fingerprint, Is.EqualTo(first.Fingerprint));
                    Assert.That(first.RequireAuthoredText("template/key", "en"), Is.EqualTo("Value {Amount}"));
                    Assert.That((await DownloadAsync(context, provider)).Fingerprint, Is.Not.EqualTo(first.Fingerprint));
                    Assert.That(File.ReadAllText(path), Is.EqualTo(before));
                    Assert.That(store.ComputeFingerprint(context.OutputRoot), Is.EqualTo(masterInputBefore));
                    Assert.That(store.Load(context.OutputRoot).Files.Count, Is.EqualTo(1));
                    Assert.That(publications, Is.Zero);
                }
            }
        }

        [Test]
        public void TemplateDownloadRejectsFailedOrForeignWorksheetAsAWhole()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("ui-fixture");
                WorksheetSyncResponse formats = TemplateResponse("FormatDefinition",
                    "format-hash", new[] { "FormatId" });
                WorksheetSyncResponse styles = WorksheetSyncResponse.Failure("READ_FAILED");
                TemplateWorksheetProvider provider = new TemplateWorksheetProvider((request, token) =>
                    Task.FromResult(request.Worksheet == "FormatDefinition" ? formats : styles));

                Assert.ThrowsAsync<IOException>(async () =>
                    await DownloadAsync(context, provider));
                styles = TemplateResponse("Foreign", "style-hash", new[] { "StyleId" });
                Assert.ThrowsAsync<InvalidDataException>(async () =>
                    await DownloadAsync(context, provider));
                Assert.That(CanonicalCsvCatalogBatch.ReadTerms(context), Is.Empty);
            }
        }

        [Test]
        public async Task TemplateConfirmationDoesNotDependOnACatalogOrAcceptChangedSettings()
        {
            TemplateWorksheetProvider provider = new TemplateWorksheetProvider((request, token) =>
                Task.FromResult(ValidResponse(request.Worksheet, "Original")));
            StringTemplateSource.Candidate review = await book.PreviewAsync(provider);
            Assert.IsFalse(File.Exists(book.FilePath));
            address = "another-book";
            Assert.ThrowsAsync<InvalidOperationException>(() => book.ConfirmAsync(review));
            Assert.IsFalse(File.Exists(book.FilePath));
            address = "template-workbook";
            provider.Credential = "another-account";
            Assert.ThrowsAsync<InvalidOperationException>(() => book.ConfirmAsync(review));
            Assert.IsFalse(File.Exists(book.FilePath));
            StringTemplateSource.Candidate fresh = await book.PreviewAsync(provider);
            await book.ConfirmAsync(fresh);
            string accepted = File.ReadAllText(book.FilePath);
            Assert.ThrowsAsync<InvalidOperationException>(() => book.ConfirmAsync(fresh));
            Assert.That(File.ReadAllText(book.FilePath), Is.EqualTo(accepted));
        }

        [Test]
        public void TemplateDownloadRejectsRevokedProviderBeforeSecondRead()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("ui-fixture");
                using CancellationTokenSource lifetime = new CancellationTokenSource();
                TemplateWorksheetProvider provider = new TemplateWorksheetProvider((request, token) =>
                {
                    lifetime.Cancel();
                    return Task.FromResult(TemplateResponse(request.Worksheet, "hash",
                        new[] { "Header" }));
                });
                Assert.CatchAsync<OperationCanceledException>(async () =>
                    await DownloadAsync(context, provider, lifetime.Token));
                Assert.That(provider.Worksheets, Is.EqualTo(new[] { "FormatDefinition" }));
            }
        }

        [Test]
        public async Task TemplateWorkbookSupportsOfflineReadAndRejectsChangedSourceOrContent()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("ui-fixture");
                TemplateWorksheetProvider provider = new TemplateWorksheetProvider((request, token) =>
                    Task.FromResult(ValidResponse(request.Worksheet, "Original")));
                LocalizationTemplateSourceSnapshot first = await DownloadAsync(context, provider);
                string path = book.FilePath;
                string content = File.ReadAllText(path);
                Assert.That(LocalizationTemplateSources.Load(context, book).Fingerprint, Is.EqualTo(first.Fingerprint));

                CanonicalCsvCatalogBatch.Commit(CanonicalCsvCatalogBatch.Prepare(context,
                    new[] { Decision(CanonicalBatchAction.AddTermAndBind, "fixture/object",
                        "template/new", "New") }), decision => true);
                LocalizationTemplateSourceSnapshot changed = LocalizationTemplateSources.Load(context, book);
                Assert.That(changed.Fingerprint, Is.Not.EqualTo(first.Fingerprint));
                Assert.That(changed.WorkbookFingerprint, Is.EqualTo(first.WorkbookFingerprint));
                Assert.That(changed.AuthoredTerms.Single().Key, Is.EqualTo("template/new"));
                Assert.That(File.ReadAllText(path), Is.EqualTo(content));

                File.WriteAllText(path, content.Replace("Original", "Corrupted"));
                Assert.Throws<InvalidDataException>(() => LocalizationTemplateSources.Load(context, book));
                File.WriteAllText(path, content);

                address = "different-workbook";
                Assert.IsTrue(context.IsCurrent);
                Assert.Throws<InvalidDataException>(() => LocalizationTemplateSources.Load(context, book));
                Assert.That(File.ReadAllText(path), Is.EqualTo(content));
            }
        }

        [Test]
        public async Task FailedTemplateDownloadKeepsThePreviousCompleteWorkbook()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("ui-fixture");
                bool fail = false;
                TemplateWorksheetProvider provider = new TemplateWorksheetProvider((request, token) =>
                    Task.FromResult(fail && request.Worksheet == "StyleDefinition"
                        ? WorksheetSyncResponse.Failure("READ_FAILED")
                        : ValidResponse(request.Worksheet, fail ? "Changed" : "Original")));

                LocalizationTemplateSourceSnapshot first = await DownloadAsync(context, provider);
                string path = book.FilePath;
                string before = File.ReadAllText(path);
                fail = true;
                Assert.ThrowsAsync<IOException>(async () =>
                    await DownloadAsync(context, provider));
                Assert.That(File.ReadAllText(path), Is.EqualTo(before));
                Assert.That(LocalizationTemplateSources.Load(context, book).Fingerprint,
                    Is.EqualTo(first.Fingerprint));
            }
        }

        [Test]
        public async Task RequiredTemplateTextUsesExactTranslatedLocaleAndExcludesRetiredKeys()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("ui-fixture");
                CanonicalBatchDecision addition = Decision(CanonicalBatchAction.AddTermAndBind,
                    "fixture/object", "template/key", "Value");
                CanonicalCsvCatalogBatch.Commit(CanonicalCsvCatalogBatch.Prepare(context,
                    new[] { addition }), decision => true);
                // Model a translated canonical CSV, as in the existing source edit fixture.
                string csvPath = Path.Combine(root, "Scripts", "Terms.csv");
                SheetsSyncCsv csv = SheetsSyncCsv.Parse(File.ReadAllText(csvPath));
                int translated = csv.EnsureColumn("ja-JP");
                csv.Put(0, translated, "値");
                File.WriteAllText(csvPath, csv.Serialize());

                TemplateWorksheetProvider provider = new TemplateWorksheetProvider((request, token) =>
                    Task.FromResult(ValidResponse(request.Worksheet, "Original")));

                await DownloadAsync(context, provider);
                LocalizationTemplateSourceSnapshot snapshot = LocalizationTemplateSources.Load(context, book);
                Assert.That(snapshot.RequireAuthoredText("template/key", "ja-JP"), Is.EqualTo("値"));
                Assert.Throws<InvalidDataException>(() => snapshot.RequireAuthoredText("template/key", "ja"));

                CanonicalCsvCatalogBatch.Commit(CanonicalCsvCatalogBatch.Prepare(context,
                    new[] {
                        Decision(CanonicalBatchAction.RemoveBinding, "fixture/object", "template/key", string.Empty),
                        Decision(CanonicalBatchAction.RetireTerm, string.Empty, "template/key", string.Empty)
                    }), decision => true);
                LocalizationTemplateSourceSnapshot retired = LocalizationTemplateSources.Load(context, book);
                Assert.Throws<InvalidDataException>(() => retired.RequireAuthoredText("template/key", "en"));
                Assert.That(snapshot.RequireAuthoredText("template/key", "ja-JP"), Is.EqualTo("値"));
            }
        }

        [Test]
        public async Task GeneratedTemplatePublicationRejectsWorkbookOrParameterDrift()
        {
            using (LocalizationAuthoringSession session = CreateSession())
            {
                LocalizationCatalogContext context = session.ForCatalog("ui-fixture");
                string row = "Original";
                TemplateWorksheetProvider provider = new TemplateWorksheetProvider((request, token) =>
                    Task.FromResult(ValidResponse(request.Worksheet, row)));

                LocalizationTemplateSourceSnapshot source = await DownloadAsync(context, provider);
                GeneratedLocalizationTerm term = new GeneratedLocalizationTerm("generated/key",
                    new Dictionary<string, string> { { "en", "Generated" }, { "ja-JP", "生成" } });
                GeneratedLocalizationTerm[] generated = new[] { term };
                string[] owned = Array.Empty<string>();
                GeneratedLocalizationPublicationPlan plan = LocalizationTemplateSources.PrepareGeneratedPublication(
                    source, "parameters-a", generated, owned);
                Assert.DoesNotThrow(() => LocalizationTemplateSources.RequireCurrentGeneratedPublication(
                    plan, book, "parameters-a", owned));
                Assert.Throws<InvalidOperationException>(() => LocalizationTemplateSources.RequireCurrentGeneratedPublication(
                    plan, book, "parameters-b", owned));
                row = "Changed";
                await DownloadAsync(context, provider);
                Assert.Throws<InvalidOperationException>(() => LocalizationTemplateSources.RequireCurrentGeneratedPublication(
                    plan, book, "parameters-a", owned));
                Assert.Throws<InvalidOperationException>(() => LocalizationTemplateSources.PrepareGeneratedPublication(
                    source, "parameters-a", generated, owned));
                Assert.That(CanonicalCsvCatalogBatch.ReadTerms(context), Is.Empty);
            }
        }

        private static readonly string[] StyleHeader =
            { "StyleId", "Color", "Bold", "Italic", "Underline", "Strikethrough", "SizeScale", "ExtraTags" };

        private static WorksheetSyncResponse ValidResponse(string worksheet, string id) =>
            worksheet == "FormatDefinition"
                ? TemplateResponse(worksheet, "format-hash", new[] { "FormatId", "RuleId", "StaticParameters" },
                    new[] { id, "Raw", "" })
                : TemplateResponse(worksheet, "style-hash", StyleHeader, new[] { "Accent", "#ffffff" });

        private static WorksheetSyncResponse TemplateResponse(string worksheet, string fingerprint,
            params string[][] rows) => new WorksheetSyncResponse {
                Succeeded = true, SpreadsheetId = "template-workbook", Worksheet = worksheet,
                SnapshotHash = fingerprint,
                Rows = rows.Select(cells => new WorksheetRow { Cells = cells }).ToArray()
            };

        private sealed class TemplateWorksheetProvider : ILocalizationWorksheetProvider
        {
            private readonly Func<WorksheetSyncRequest, CancellationToken, Task<WorksheetSyncResponse>> read;
            public readonly List<string> Worksheets = new List<string>();

            public TemplateWorksheetProvider(
                Func<WorksheetSyncRequest, CancellationToken, Task<WorksheetSyncResponse>> read) =>
                this.read = read;

            public Task<WorksheetSyncResponse> ExecuteAsync(WorksheetSyncRequest request,
                CancellationToken cancellationToken)
            {
                Assert.That(request.Operation, Is.EqualTo("ReadWorksheet"));
                Assert.That(request.SpreadsheetAddress, Is.EqualTo("template-workbook"));
                Assert.That(request.Writes, Is.Empty);
                Assert.That(request.Appends, Is.Empty);
                Worksheets.Add(request.Worksheet);
                return read(request, cancellationToken);
            }

            public bool TryParseAddress(string address, out string spreadsheetId)
            {
                spreadsheetId = address;
                return address == "template-workbook";
            }

            public bool HasSavedCredentialPath => false;
            public bool SavedCredentialFileExists => false;
            public string EffectiveCredentialSource => "Fixture";
            public string CredentialHelp => string.Empty;
            public string CredentialFileExtension => string.Empty;
            public string DescribeDiagnostic(string code) => code;
            public string Credential = "fixture-credentials";
            public string CredentialSelectionFingerprint(string manualPath) => Credential;
            public void RememberCredentialPath(string path) => throw new NotSupportedException();
            public void ClearSavedCredentialPath() => throw new NotSupportedException();
        }

        private LocalizationAuthoringSession CreateSession()
        {
            LocalizationCatalogConfiguration catalog = new LocalizationCatalogConfiguration {
                Id = "ui-fixture", DisplayName = "UI fixture", Enabled = true,
                SourceBindingId = CanonicalCsvLocalizationSourceAdapter.SourceBindingId,
                OutputRoot = root,
                MasterTableOutputPath = Path.Combine(container, "Master.csv"),
            };
            return new LocalizationAuthoringSession(new LocalizationAuthoringConfiguration {
                SelectedCatalogId = catalog.Id,
                SourceLocale = "en",
                GeneratedLocales = new List<string> { "ja-JP" },
                Catalogs = new List<LocalizationCatalogConfiguration> { catalog }
            });
        }

        private static CanonicalBatchDecision Decision(CanonicalBatchAction action,
            string locator, string key, string source)
        {
            return new CanonicalBatchDecision {
                Action = action, ProviderId = "unity-ui", TargetLocator = locator,
                TermKey = key, SourceText = source, Context = "Fixture"
            };
        }
    }
}
