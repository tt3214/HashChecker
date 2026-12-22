using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using HashChecker.Core;
using WUH.Shared;

namespace HashChecker.UI
{
    public sealed class MainForm : UtilityForm
    {
        private readonly StatusPanel _status;
        private readonly Label _fileName;
        private readonly Label _fileInfo;
        private readonly ComboBox _algorithm;
        private readonly TextBox _actual;
        private readonly Button _copy;
        private readonly ProgressBar _progress;
        private readonly TextBox _expected;
        private readonly Label _expectedHint;
        private string _path;
        private string _actualHex;
        private Algorithm _actualAlgorithm;
        private CancellationTokenSource _cts;
        private bool _settingExpected;
        private readonly ToolTip _tip = new ToolTip();

        public MainForm(string[] args) : base("Hash Checker", "Check that a downloaded file is genuine and undamaged.", 460)
        {
            _status = NewStatusPanel();
            _status.Margin = new Padding(0, 0, 0, S(14));
            Root.Controls.Add(_status);

            Root.Controls.Add(FieldLabel("File"));
            var fileRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, S(2), 0, S(12)), MinimumSize = new Size(ContentWidth, 0) };
            fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ContentWidth - S(120)));
            fileRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(120)));
            var fileText = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            _fileName = new Label { Text = "No file chosen", AutoSize = true, AutoEllipsis = true, MaximumSize = new Size(ContentWidth - S(128), 0), Font = new Font("Segoe UI Semibold", 9.75f), Margin = Padding.Empty, UseMnemonic = false };
            _fileInfo = new Label { Text = "Drag a file onto this window, or choose one.", AutoSize = true, MaximumSize = new Size(ContentWidth - S(128), 0), ForeColor = Theme.MutedText, Margin = Padding.Empty, UseMnemonic = false };
            fileText.Controls.Add(_fileName);
            fileText.Controls.Add(_fileInfo);
            var choose = SecondaryButton("Choose file…", 120);
            choose.Margin = Padding.Empty;
            choose.Click += (s, e) => ChooseFile();
            fileRow.Controls.Add(fileText, 0, 0);
            fileRow.Controls.Add(choose, 1, 0);
            Root.Controls.Add(fileRow);

            Root.Controls.Add(FieldLabel("Checksum type"));
            _algorithm = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = S(260),
                // Light: the native style has a visible border. Dark: flat, so it can take the dark colours.
                FlatStyle = Theme.IsDark ? FlatStyle.Flat : FlatStyle.System,
                BackColor = Theme.InputBackground,
                ForeColor = Theme.Text,
                Margin = new Padding(0, S(2), 0, S(12)),
            };
            foreach (var a in Algorithms.All)
                _algorithm.Items.Add(Algorithms.Name(a) + (a == Algorithm.Sha256 ? " (most common)" : Algorithms.IsWeak(a) ? " (older, weaker)" : ""));
            _algorithm.SelectedIndex = 0;
            _algorithm.SelectedIndexChanged += async (s, e) => await ComputeAsync();
            Root.Controls.Add(_algorithm);

            Root.Controls.Add(FieldLabel("Checksum of this file"));
            var actualRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, S(2), 0, S(2)), MinimumSize = new Size(ContentWidth, 0) };
            actualRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ContentWidth - S(84)));
            actualRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(84)));
            _actual = MonoBox(readOnly: true);
            _actual.Width = ContentWidth - S(92);
            _copy = SecondaryButton("Copy", 84);
            _copy.Margin = Padding.Empty;
            _copy.Enabled = false;
            _copy.Click += (s, e) => CopyActual();
            actualRow.Controls.Add(_actual, 0, 0);
            actualRow.Controls.Add(_copy, 1, 0);
            Root.Controls.Add(actualRow);
            _progress = new ProgressBar { Width = ContentWidth, Height = S(6), Margin = new Padding(0, S(2), 0, S(10)), Visible = false };
            Root.Controls.Add(_progress);
            Root.Controls.Add(new Label { Height = S(8), Margin = Padding.Empty });

            Root.Controls.Add(FieldLabel("Published checksum (to compare)"));
            _expected = MonoBox(readOnly: false);
            _expected.Width = ContentWidth - S(92); // same width as the box above, so both hashes wrap alike
            _expected.TextChanged += async (s, e) => { if (!_settingExpected) await OnExpectedChangedAsync(true); };
            Root.Controls.Add(_expected);
            _expectedHint = HintLabel("Paste the checksum from the website you downloaded the file from.");
            _expectedHint.Margin = new Padding(0, S(2), 0, S(16));
            Root.Controls.Add(_expectedHint);

            var close = PrimaryButton("Close", 96);
            close.Click += (s, e) => Close();
            Root.Controls.Add(ButtonRow(close));
            Root.Controls.Add(FooterLabel("Version " + Version + "  ·  Everything happens on this PC. Files and checksums are never uploaded."));
            CancelButton = close;

            AllowDrop = true;
            DragEnter += (s, e) => e.Effect = SingleFile(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += async (s, e) => { var f = SingleFile(e.Data); if (f != null) await LoadFileAsync(f); };

            _status.Show(StatusKind.Info, "Choose a file to check.", "Drag it onto this window, or select Choose file.");
            var startFile = args?.FirstOrDefault(a => !a.StartsWith("--"));
            if (startFile != null) Shown += async (s, e) => await LoadFileAsync(startFile);
        }

        private TextBox MonoBox(bool readOnly) => new TextBox
        {
            ReadOnly = readOnly,
            Multiline = true,
            WordWrap = true,
            Height = S(44),
            Font = new Font("Consolas", 9.75f),
            BackColor = Theme.InputBackground,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = Padding.Empty,
            ScrollBars = ScrollBars.None,
        };

        private static string SingleFile(IDataObject data)
        {
            if (!(data.GetData(DataFormats.FileDrop) is string[] files) || files.Length != 1) return null;
            return File.Exists(files[0]) ? files[0] : null;
        }

        private Algorithm SelectedAlgorithm => Algorithms.All[_algorithm.SelectedIndex];

        private void ChooseFile()
        {
            using (var dialog = new OpenFileDialog { Title = "Choose the file to check", Filter = "All files (*.*)|*.*" })
                if (dialog.ShowDialog(this) == DialogResult.OK) _ = LoadFileAsync(dialog.FileName);
        }

        private async Task LoadFileAsync(string path)
        {
            FileInfo info;
            try
            {
                info = new FileInfo(path);
                if (!info.Exists) throw new FileNotFoundException();
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is NotSupportedException)
            {
                _status.Show(StatusKind.Error, "That file could not be found.");
                return;
            }
            _path = info.FullName;
            _fileName.Text = info.Name;
            _fileInfo.Text = Checksum.FormatSize(info.Length) + "  ·  in " + (info.Directory?.Name ?? ""); // full path only in the tooltip
            _tip.SetToolTip(_fileName, info.FullName);
            _tip.SetToolTip(_fileInfo, info.FullName);

            // Prefill the published checksum: a checksum file next to it, otherwise a hash on the clipboard.
            SetExpected("", "Paste the checksum from the website you downloaded the file from.");
            var sidecar = Checksum.FindSidecar(_path);
            var parsedSidecar = sidecar == null ? null : Checksum.Parse(sidecar.Value.Text, info.Name);
            if (parsedSidecar != null)
                SetExpected(parsedSidecar.Hex, "Filled in from " + sidecar.Value.Source + " next to the file. For real proof, compare with the website too.");
            else if (ClipboardHash() is ParsedChecksum clip)
                SetExpected(clip.Hex, "Pasted from the clipboard.");

            await OnExpectedChangedAsync(false);
            if (_actualHex == null || _actualAlgorithm != SelectedAlgorithm) await ComputeAsync();
        }

        private static ParsedChecksum ClipboardHash()
        {
            try
            {
                var text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
                return text != null && text.Length <= 300 ? Checksum.Parse(text) : null;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                return null;
            }
        }

        private void SetExpected(string text, string hint)
        {
            _settingExpected = true;
            _expected.Text = text;
            _settingExpected = false;
            _expectedHint.Text = hint;
        }

        /// <summary>If the pasted checksum is a different type, switch to it (which recalculates); otherwise just compare.</summary>
        private async Task OnExpectedChangedAsync(bool typed)
        {
            if (typed && _expected.Text.Length == 0) _expectedHint.Text = "Paste the checksum from the website you downloaded the file from.";
            var parsed = Checksum.Parse(_expected.Text, _path == null ? null : Path.GetFileName(_path), SelectedAlgorithm);
            if (parsed != null && parsed.Algorithm != SelectedAlgorithm)
            {
                _algorithm.SelectedIndex = Array.IndexOf(Algorithms.All, parsed.Algorithm); // triggers ComputeAsync
                if (typed) _expectedHint.Text = "Switched to " + Algorithms.Name(parsed.Algorithm) + " to match the checksum you pasted.";
                return;
            }
            ShowResult();
            await Task.CompletedTask;
        }

        private async Task ComputeAsync()
        {
            _actualHex = null;
            _actual.Text = "";
            _copy.Enabled = false;
            if (_path == null) return;
            _cts?.Cancel();
            var cts = _cts = new CancellationTokenSource();
            var algorithm = SelectedAlgorithm;
            _progress.Value = 0;
            _progress.Visible = true;
            _status.Show(StatusKind.Progress, "Calculating the " + Algorithms.Name(algorithm) + " checksum…",
                "Large files can take a while.");
            var progress = new Progress<double>(p => { if (!cts.IsCancellationRequested) _progress.Value = (int)(p * 100); });
            try
            {
                var path = _path;
                var hex = await Task.Run(() => Checksum.ComputeFile(path, algorithm, progress, cts.Token));
                if (cts.IsCancellationRequested || IsDisposed) return;
                _actualHex = hex;
                _actualAlgorithm = algorithm;
                _actual.Text = hex;
                _copy.Enabled = true;
                ShowResult();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                if (!cts.IsCancellationRequested)
                    _status.Show(StatusKind.Error, "The file could not be read.", "It may be open in another program, or you may not have permission to read it.");
            }
            finally
            {
                if (_cts == cts)
                {
                    _progress.Visible = false;
                    _cts = null;
                }
            }
        }

        private void ShowResult()
        {
            if (_path == null || _actualHex == null) return;
            var weak = Algorithms.IsWeak(_actualAlgorithm)
                ? " " + Algorithms.Name(_actualAlgorithm) + " only shows the download is not damaged: it cannot prove the file was not tampered with."
                : "";
            switch (Checksum.Compare(_actualHex, _expected.Text))
            {
                case CompareResult.Match:
                    _status.Show(StatusKind.Success, "Match: this is exactly the published file.", "It downloaded correctly and has not been changed." + weak);
                    break;
                case CompareResult.Mismatch:
                    _status.Show(StatusKind.Error, "No match: this file is different from the published one.",
                        "Do not open it. Download it again from the official website. If it still does not match, the file may have been changed.");
                    break;
                case CompareResult.Invalid:
                    _status.Show(StatusKind.Warning, "That does not look like a complete " + Algorithms.Name(_actualAlgorithm) + " checksum.",
                        "It should be " + Algorithms.HexLength(_actualAlgorithm) + " characters long, using 0–9 and a–f. Check that you copied all of it.");
                    break;
                default:
                    _status.Show(StatusKind.Info, "Checksum calculated.", "Paste the published checksum below to compare.");
                    break;
            }
        }

        private void CopyActual()
        {
            try
            {
                Clipboard.SetText(_actualHex ?? "");
                _copy.Text = "Copied";
                var t = new System.Windows.Forms.Timer { Interval = 2000 };
                t.Tick += (s, e) => { _copy.Text = "Copy"; t.Dispose(); };
                t.Start();
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _cts?.Cancel();
            base.OnFormClosing(e);
        }
    }
}
