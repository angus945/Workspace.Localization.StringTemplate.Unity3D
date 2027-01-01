using System;
using System.IO;
using System.Linq;
using System.Threading;
using Framework.Localization.Authoring.Unity3D;
using UnityEngine;
using UnityEngine.UIElements;

namespace Framework.Localization.Generation.Unity3D
{
    /// <summary>Standalone source in Localization settings. Never exposes a writable translation catalog.</summary>
    public sealed class StringTemplateAuthoring : IRemoteAuthorDownload
    {
        private readonly StringTemplateSource source;
        private readonly ILocalizationWorksheetProvider provider;
        private readonly Action<string> saveAddress;
        private CancellationTokenSource operation;
        private StringTemplateSource.Candidate pending;
        private string message;
        private string local;
        private bool disposed;

        public StringTemplateAuthoring(StringTemplateSource source, ILocalizationWorksheetProvider provider,
            Action<string> saveAddress)
        {
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            this.provider = provider ?? throw new ArgumentNullException(nameof(provider));
            this.saveAddress = saveAddress ?? throw new ArgumentNullException(nameof(saveAddress));
        }

        public LocalizationSourceGroup Group => LocalizationSourceGroup.Integration;
        public string SourceId => source.SourceId;
        public string Label => "字串模板 · String Template";
        public string DownloadScope => "2 張表 · 格式與樣式";
        public bool Busy => operation != null;
        public bool HasPendingReview => pending != null;
        public string Status => Busy ? message : HasPendingReview ? "待確認下載" : message ?? local;
        public event Action Changed;
        public event Action SourceChanged;

        public void Activate() => Refresh();

        private void Refresh()
        {
            try { local = "本機版本 " + source.Load().Fingerprint.Substring(0, 12); }
            catch (FileNotFoundException) { local = "尚未下載"; }
            catch (Exception error) { local = error.Message; }
        }

        public void Build(VisualElement actions, VisualElement settings, VisualElement tools)
        {
            actions.Add(new Label("格式與樣式   ·   FormatDefinition、StyleDefinition"));
            Label status = new Label(message ?? local) { enableRichText = false, name = "loc.template.status" };
            status.AddToClassList("description");
            actions.Add(status);
            VisualElement buttons = new VisualElement();
            buttons.AddToClassList("buttons");
            actions.Add(buttons);
            if (Busy || HasPendingReview)
                buttons.Add(new Button(Cancel) { text = "取消", name = "loc.cancel" });
            if (!Busy)
            {
                Button action = HasPendingReview
                    ? new Button(() => Run(pending)) { text = "確認更新本機", name = "loc.confirm" }
                    : new Button(() => Download(false)) { text = "下載到本機", name = "loc.download" };
                action.AddToClassList("primary");
                buttons.Add(action);
            }

            TextField field = new TextField("模板工作簿 ID 或網址") {
                value = source.Address, isDelayed = true, name = "loc.template.address"
            };
            field.AddToClassList("workbook");
            field.SetEnabled(!Busy && !HasPendingReview);
            field.RegisterValueChangedCallback(evt =>
            {
                saveAddress(evt.newValue.Trim());
                message = null;
                Refresh();
                SourceChanged?.Invoke();
                Changed?.Invoke();
            });
            settings.Add(field);
            settings.Add(new Label("本機位置   " + LocalizationCsvPathUtility.ToStoredPath(source.FilePath)));
            settings.Add(new Label("確認後供文字生成使用。此來源不發布到遊戲。"));
        }

        public void Download(bool publishAfterReview)
        {
            if (publishAfterReview) throw new InvalidOperationException("Templates have no publication target.");
            if (Busy || HasPendingReview) throw new InvalidOperationException("請先完成或取消目前的模板下載。");
            Run(null);
        }

        private async void Run(StringTemplateSource.Candidate review)
        {
            if (disposed || Busy) return;
            using CancellationTokenSource active = new CancellationTokenSource();
            operation = active;
            message = review == null ? "正在讀取格式與樣式…" : "正在核對工作簿與本機版本…";
            Changed?.Invoke();
            try
            {
                if (review == null)
                {
                    StringTemplateSource.Candidate candidate = await source.PreviewAsync(provider, active.Token);
                    if (operation != active) return;
                    if (!candidate.Changed)
                    {
                        Refresh();
                        message = "與線上版本相同，無需更新。";
                        return;
                    }
                    pending = candidate;
                    string[] changes = candidate.DescribeChanges().ToArray();
                    message = "格式異動 " + changes.Count(row => row.StartsWith("Format ", StringComparison.Ordinal)) +
                        " 列，樣式異動 " + changes.Count(row => row.StartsWith("Style ", StringComparison.Ordinal)) +
                        " 列。確認後更新本機版本 " + candidate.Fingerprint.Substring(0, 12) + "。";
                    Debug.Log(message + "\n" + string.Join("\n", changes));
                }
                else
                {
                    await source.ConfirmAsync(review, active.Token);
                    if (operation != active) return;
                    pending = null;
                    Refresh();
                    message = "已更新並讀回 · " + local;
                    SourceChanged?.Invoke();
                }
            }
            catch (Exception error)
            {
                if (operation != active) return;
                pending = null;
                message = error.Message;
            }
            finally
            {
                if (operation == active)
                {
                    operation = null;
                    Changed?.Invoke();
                }
            }
        }

        private void Cancel()
        {
            Deactivate();
            message = "已取消，未寫入本機。";
            Changed?.Invoke();
        }

        public void Deactivate()
        {
            CancellationTokenSource previous = operation;
            operation = null;
            previous?.Cancel();
            pending = null;
            message = null;
        }

        public void Dispose()
        {
            disposed = true;
            Deactivate();
            SourceChanged = null;
            Changed = null;
        }
    }
}
