using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Framework.Localization.Authoring.Unity3D;
using Framework.StringTemplate.Presentation;
using Module.StringTemplate.Rendering;
using UnityEngine;

namespace Framework.Localization.Generation.Unity3D
{
    /// <summary>One reviewed Format/Style file, independent of all translation catalogs.</summary>
    public sealed class StringTemplateSource
    {
        private readonly Func<string> readAddress;
        public string SourceId { get; }
        public string Address => readAddress()?.Trim() ?? string.Empty;
        public string FilePath { get; }

        public StringTemplateSource(string sourceId, string directory, Func<string> readAddress)
        {
            if (string.IsNullOrWhiteSpace(sourceId)) throw new ArgumentException(nameof(sourceId));
            SourceId = sourceId;
            FilePath = Path.Combine(LocalizationCsvPathUtility.ResolveAbsolutePath(directory), "template-workbook.json");
            this.readAddress = readAddress ?? throw new ArgumentNullException(nameof(readAddress));
        }

        [Serializable]
        private sealed class WorkbookFile
        {
            public int schemaVersion;
            public string sourceId;
            public string sourceAddress;
            public string spreadsheetId;
            public string formatFingerprint;
            public string styleFingerprint;
            public WorksheetRow[] formatRows;
            public WorksheetRow[] styleRows;
            public string workbookFingerprint;
        }

        internal sealed class Workbook
        {
            internal string Fingerprint { get; }
            internal IReadOnlyList<IReadOnlyList<string>> FormatRows { get; }
            internal IReadOnlyList<IReadOnlyList<string>> StyleRows { get; }

            internal Workbook(string fingerprint, IReadOnlyList<IReadOnlyList<string>> formats,
                IReadOnlyList<IReadOnlyList<string>> styles)
            {
                Fingerprint = fingerprint;
                FormatRows = formats;
                StyleRows = styles;
            }
        }

        public sealed class Candidate
        {
            internal readonly StringTemplateSource Source;
            internal readonly string Before;
            internal readonly string Content;
            internal readonly long Revision;
            internal readonly string Credentials;
            internal readonly string CredentialIdentity;
            internal readonly ILocalizationWorksheetProvider Provider;
            public string Fingerprint { get; }
            public string Address { get; }
            internal Candidate(StringTemplateSource source, string address, string before, string content,
                long revision, ILocalizationWorksheetProvider provider, string credentials, string identity, string fingerprint)
            {
                Source = source;
                Address = address;
                Before = before;
                Content = content;
                Revision = revision;
                Provider = provider;
                Credentials = credentials;
                CredentialIdentity = identity;
                Fingerprint = fingerprint;
            }

            // Git checkouts can use CRLF. Keep the original bytes for stale checks and rollback.
            public bool Changed => Before?.Replace("\r\n", "\n") != Content.Replace("\r\n", "\n");

            public IEnumerable<string> DescribeChanges()
            {
                if (!Changed) yield break;
                WorkbookFile old = Before == null ? null : JsonUtility.FromJson<WorkbookFile>(Before);
                WorkbookFile next = JsonUtility.FromJson<WorkbookFile>(Content);
                foreach (string row in Compare("Format", old?.formatRows, next.formatRows)) yield return row;
                foreach (string row in Compare("Style", old?.styleRows, next.styleRows)) yield return row;

                static IEnumerable<string> Compare(string sheet, WorksheetRow[] before, WorksheetRow[] after)
                {
                    int length = before?.Length ?? 0;
                    for (int i = 0; i < Math.Max(length, after.Length); i++)
                    {
                        string left = i < length ? JsonUtility.ToJson(before[i]) : null;
                        string right = i < after.Length ? JsonUtility.ToJson(after[i]) : null;
                        if (left != right)
                            yield return sheet + " row " + (i + 1) + ": " + (left ?? "∅") + " → " + (right ?? "∅");
                    }
                }
            }
        }

        public async Task<Candidate> PreviewAsync(ILocalizationWorksheetProvider provider,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string address = Address;
            if (!provider.TryParseAddress(address, out string spreadsheetId) || string.IsNullOrWhiteSpace(spreadsheetId))
                throw new InvalidOperationException("請設定有效的模板工作簿 ID 或網址。");
            long revision = LocalizationEditorComposition.Revision;
            string credentials = provider.CredentialSelectionFingerprint(string.Empty);
            string before = ReadExisting(FilePath);
            if (before != null) ReadOwnedFile(before);

            void RequireCurrent()
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Address != address || revision != LocalizationEditorComposition.Revision ||
                    credentials != provider.CredentialSelectionFingerprint(string.Empty))
                    throw new InvalidOperationException("模板設定或連線已變更，請重新下載。");
            }

            WorksheetSyncResponse formats = await LocalizationWorksheetReader.ReadAsync(provider,
                spreadsheetId, "FormatDefinition", cancellationToken);
            RequireCurrent();
            IReadOnlyList<IReadOnlyList<string>> formatRows = FreezeRows(formats.Rows, "FormatDefinition");
            string formatFingerprint = formats.SnapshotHash;

            WorksheetSyncResponse styles = await LocalizationWorksheetReader.ReadAsync(provider,
                spreadsheetId, "StyleDefinition", cancellationToken);
            RequireCurrent();
            IReadOnlyList<IReadOnlyList<string>> styleRows = FreezeRows(styles.Rows, "StyleDefinition");
            string styleFingerprint = styles.SnapshotHash;

            if (formats.CredentialIdentity != styles.CredentialIdentity)
                throw new InvalidDataException("Template credential identity changed.");
            WorkbookFile file = new WorkbookFile {
                schemaVersion = 2, sourceId = SourceId,
                sourceAddress = address, spreadsheetId = spreadsheetId,
                formatFingerprint = formatFingerprint, styleFingerprint = styleFingerprint,
                formatRows = CopyRows(formatRows), styleRows = CopyRows(styleRows)
            };
            file.workbookFingerprint = Fingerprint(file, formatRows, styleRows);
            string content = JsonUtility.ToJson(file, true);
            Workbook workbook = Decode(content);
            PresentationCompilationResult compiled = PresentationCompiler.Compile(Array.Empty<TemplateDefinition>(),
                TemplateWorkbookAdmission.ReadFormats(workbook), TemplateWorkbookAdmission.ReadStyles(workbook),
                ConverterRegistry.CreateDefault(), cancellationToken);
            if (!compiled.IsSuccess)
                throw new InvalidDataException(string.Join("\n", compiled.Diagnostics.Select(d => d.Code + " " + d.Message)));
            RequireCurrent();
            if (ReadExisting(FilePath) != before)
                throw new InvalidOperationException("模板檔案已變更，請重新下載。");
            return new Candidate(this, address, before, content, revision, provider, credentials,
                formats.CredentialIdentity, workbook.Fingerprint);
        }

        public async Task ConfirmAsync(Candidate review, CancellationToken cancellationToken = default)
        {
            if (review == null || review.Source != this || review.Address != Address ||
                review.Revision != LocalizationEditorComposition.Revision ||
                review.Credentials != review.Provider.CredentialSelectionFingerprint(string.Empty))
                throw new InvalidOperationException("設定或憑證已變更，請重新下載。");
            Candidate fresh = await PreviewAsync(review.Provider, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (fresh.Before != review.Before || fresh.Content != review.Content ||
                fresh.CredentialIdentity != review.CredentialIdentity || fresh.Credentials != review.Credentials ||
                fresh.Revision != review.Revision)
                throw new InvalidOperationException("模板或憑證已變更，請重新下載。");
            if (review.Changed) Replace(review);
        }

        private void Replace(Candidate review)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string staging = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string backup = staging + ".bak";
            bool replaced = false;
            try
            {
                File.WriteAllText(staging, review.Content, new UTF8Encoding(false, true));
                if (ReadExisting(FilePath) != review.Before)
                    throw new InvalidOperationException("模板檔案已變更，請重新下載。");
                if (review.Before == null) File.Move(staging, FilePath);
                else File.Replace(staging, FilePath, backup);
                replaced = true;
                if ((review.Before != null && ReadExisting(backup) != review.Before) ||
                    Load().Fingerprint != review.Fingerprint)
                    throw new IOException("Template workbook replacement or readback failed.");
            }
            catch
            {
                if (replaced)
                {
                    if (review.Before == null) File.Delete(FilePath);
                    else File.Replace(backup, FilePath, null);
                }
                throw;
            }
            finally { File.Delete(staging); }
            if (review.Before != null) File.Delete(backup);
        }

        internal Workbook Load()
        {
            string content = ReadExisting(FilePath);
            if (content == null) throw new FileNotFoundException("請先下載並確認 String Template。", FilePath);
            return Decode(content);
        }

        private Workbook Decode(string content)
        {
            WorkbookFile file = ReadOwnedFile(content);
            if (file.sourceAddress != Address)
                throw new InvalidDataException("模板工作簿設定已變更，請重新下載。");
            IReadOnlyList<IReadOnlyList<string>> formats = FreezeRows(file.formatRows, "FormatDefinition");
            IReadOnlyList<IReadOnlyList<string>> styles = FreezeRows(file.styleRows, "StyleDefinition");
            if (Fingerprint(file, formats, styles) != file.workbookFingerprint)
                throw new InvalidDataException("Downloaded template workbook content fingerprint does not match.");
            return new Workbook(file.workbookFingerprint, formats, styles);
        }

        private static string Fingerprint(WorkbookFile file, IReadOnlyList<IReadOnlyList<string>> formats,
            IReadOnlyList<IReadOnlyList<string>> styles) => LocalizationTemplateSourceSnapshot.Hash(writer =>
        {
            writer.Write("localization-template-workbook-v2");
            writer.Write(file.sourceId);
            writer.Write(file.sourceAddress);
            writer.Write(file.spreadsheetId);
            WriteWorksheet(writer, "FormatDefinition", file.formatFingerprint, formats);
            WriteWorksheet(writer, "StyleDefinition", file.styleFingerprint, styles);
        });

        private static void WriteWorksheet(BinaryWriter writer, string name, string fingerprint,
            IReadOnlyList<IReadOnlyList<string>> rows)
        {
            writer.Write(name);
            writer.Write(fingerprint);
            writer.Write(rows.Count);
            foreach (IReadOnlyList<string> row in rows)
            {
                writer.Write(row.Count);
                foreach (string cell in row) writer.Write(cell);
            }
        }

        private static string ReadExisting(string path)
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new InvalidDataException("Template workbook destination must be an ordinary file.");
            return File.ReadAllText(path);
        }

        private WorkbookFile ReadOwnedFile(string content)
        {
            WorkbookFile file = JsonUtility.FromJson<WorkbookFile>(content);
            if (file == null || file.schemaVersion != 2 ||
                !string.Equals(file.sourceId, SourceId, StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(file.sourceAddress) ||
                string.IsNullOrWhiteSpace(file.spreadsheetId) ||
                string.IsNullOrWhiteSpace(file.formatFingerprint) ||
                string.IsNullOrWhiteSpace(file.styleFingerprint) ||
                string.IsNullOrWhiteSpace(file.workbookFingerprint))
                throw new InvalidDataException("Template workbook file has invalid ownership or schema.");
            return file;
        }

        private static IReadOnlyList<IReadOnlyList<string>> FreezeRows(
            WorksheetRow[] sourceRows, string worksheet)
        {
            if (sourceRows == null)
                throw new InvalidDataException("Template worksheet rows are missing: " + worksheet);
            List<IReadOnlyList<string>> rows = new List<IReadOnlyList<string>>(sourceRows.Length);
            foreach (WorksheetRow row in sourceRows)
            {
                if (row?.Cells == null || row.Cells.Any(cell => cell == null))
                    throw new InvalidDataException("Template worksheet returned an invalid row: " + worksheet);
                rows.Add(Array.AsReadOnly(row.Cells.ToArray()));
            }
            return rows.AsReadOnly();
        }

        private static WorksheetRow[] CopyRows(IReadOnlyList<IReadOnlyList<string>> rows) =>
            rows.Select(row => new WorksheetRow { Cells = row.ToArray() }).ToArray();

    }
}
