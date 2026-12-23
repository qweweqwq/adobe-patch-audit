using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

[assembly: AssemblyTitle("Adobe Patch Audit")]
[assembly: AssemblyProduct("Adobe Patch Audit Desktop")]
[assembly: AssemblyVersion("0.4.0.0")]
[assembly: AssemblyFileVersion("0.4.0.0")]

namespace PatchAudit
{
    internal sealed class Desktop
    {
        private readonly Store files;
        private Store store;
        private readonly string vault;
        internal readonly Window Window;
        private bool zh = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
        private bool busy, demo, restored;
        private Inspection active;
        private List<string> recent = new List<string>();
        private string demoFolder;
        private string T(string cn, string en) { return zh ? cn : en; }
        private TElement Get<TElement>(string name) where TElement : FrameworkElement
        {
            return (TElement)Window.FindName(name);
        }
        private TextBlock Label(string name) { return Get<TextBlock>(name); }
        private Button Button(string name) { return Get<Button>(name); }
        private static SolidColorBrush Ink(string hex)
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
        private static Visibility Visible(bool b) { return b ? Visibility.Visible : Visibility.Collapsed; }
        private static string Bytes(long size)
        {
            string[] units = { " B", " KiB", " MiB", " GiB", " TiB" };
            int unit = 0;
            double n = size;
            while (n >= 1024 && unit < units.Length - 1) { n /= 1024; unit++; }
            return n.ToString("0.##", CultureInfo.CurrentCulture) + units[unit];
        }

        [STAThread]
        public static void Main()
        {
            var app = new Application();
            var desktop = new Desktop(Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "AdobePatchAudit", "Backups"));
            app.Run(desktop.Window);
        }

        internal Desktop(string location)
        {
            vault = location;
            store = files = new Store(vault);
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(xaml);
            Window.Height = Math.Min(Window.Height, SystemParameters.WorkArea.Height - 12);
            Window.Width = Math.Min(Window.Width, SystemParameters.WorkArea.Width - 12);
            Window.Closing += (s, e) => { if (busy) e.Cancel = true; };
            Window.Closed += (s, e) => RemoveSample();
            Button("Language").Click += (s, e) => { zh = !zh; Render(); };
            Button("Open").Click += (s, e) => Pick();
            Button("Library").Click += async (s, e) => await Home();
            Button("Location").Click += (s, e) => ShowFolder();
            Button("Action").Click += (s, e) => { if (active == null) Pick(); else Save(); };
            Button("Secondary").Click += (s, e) => { if (active == null) Sample(); else Scan(active.Target, demo); };
            Button("Copy").Click += (s, e) => {
                try { Clipboard.SetText(active.Current.Digest); Notice(T("已复制 SHA-256。","SHA-256 copied.")); }
                catch (System.Runtime.InteropServices.ExternalException) { Notice(T("剪贴板正忙，请重试。","Clipboard busy. Try again.")); }
            };
            Button("Check").Click += (s, e) => {
                var panel = Get<DockPanel>("MatchPanel");
                panel.Visibility = Visible(panel.Visibility != Visibility.Visible);
                if (panel.Visibility == Visibility.Visible) Get<TextBox>("Input").Focus();
            };
            Get<TextBox>("Input").TextChanged += (s, e) => Compare();
            Window.PreviewDragOver += (s, e) => {
                e.Effects = !busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            Window.PreviewDrop += (s, e) => {
                e.Handled = true;
                if (busy) return;
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths == null || paths.Length != 1 || Directory.Exists(paths[0]))
                    Notice(T("请一次拖入一个文件。","Drop one file at a time."));
                else OpenSelection(paths[0]);
            };
            Window.PreviewKeyDown += (s, e) => {
                if (busy) return;
                if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control) Pick();
                if (e.Key == Key.F5 && active != null) Scan(active.Target, demo);
            };
            Window.Loaded += async (s, e) => await Home();
            Render();
        }

        private void Notice(string message)
        {
            Label("Notice").Text = message;
            Label("Notice").ToolTip = message;
        }

        private void Busy(bool value)
        {
            busy = value;
            Get<DockPanel>("Top").IsEnabled = !value;
            Get<StackPanel>("Body").IsEnabled = !value;
            Get<ProgressBar>("Progress").Visibility = Visible(value);
            Window.Cursor = value ? Cursors.Wait : null;
        }

        private async Task Run(string status, Func<Task> operation)
        {
            if (busy) return;
            Busy(true);
            Notice(status);
            try { await operation(); }
            catch (Exception e)
            {
                string reason = e is InvalidDataException ? T("文件或备份已变化，或校验未通过。请重新检测。","File or backup changed, or verification failed. Rescan.") :
                    e is UnauthorizedAccessException ? T("没有访问权限。请检查文件和目录权限。","Access denied. Check file and folder permissions.") :
                    e is FileNotFoundException ? T("未找到文件或可用备份。","No file or usable backup found.") :
                    T("操作未完成。请检查文件占用、路径和剩余空间。","Could not complete the operation. Check locks, paths and free space.");
                Notice(reason);
                MessageBox.Show(Window, reason + "\n\n" + e.Message, "Adobe Patch Audit",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { Busy(false); }
        }

        private async Task Home()
        {
            await Run(T("正在读取备份库…","Reading backup library…"), async () => {
                recent = await Task.Run(() => files.Library());
                Present(null, false);
            });
        }

        private void Pick()
        {
            var picker = new OpenFileDialog {
                Title = T("选择要检测的文件","Choose a file to inspect"),
                Filter = T("所有文件|*.*|程序和组件|*.exe;*.dll","All files|*.*|Programs and libraries|*.exe;*.dll"),
                Multiselect = false, CheckFileExists = true, RestoreDirectory = true
            };
            if (picker.ShowDialog(Window) == true) OpenSelection(picker.FileName);
        }

        private void OpenSelection(string path)
        {
            string original = Store.LegacyTarget(path);
            if (original != null)
            {
                var choice = MessageBox.Show(Window,
                    T("这是旧版备份吗？选择“是”以查看下列原文件的备份历史，选择“否”仅检测所选文件。",
                      "Is this a legacy backup? Choose Yes to inspect the original below, or No to open the selected file itself.")
                    + "\n\n" + original, T("识别 .bak 备份","Open .bak file"),
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);
                if (choice == MessageBoxResult.Cancel) return;
                if (choice == MessageBoxResult.Yes) path = original;
            }
            Scan(path, false);
        }

        private async void Scan(string path, bool example)
        {
            var source = example ? store : files;
            await Run(T("正在读取文件并核对备份…","Checking file and backup contents…"), async () => {
                var result = await Task.Run(() => source.Inspect(path));
                Present(result, example);
            });
        }

        private void ShowFolder()
        {
            try
            {
                if (!Directory.Exists(vault)) { Notice(T("创建首份备份后即可打开文件夹。","Create your first backup to open the folder.")); return; }
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                Process.Start(new ProcessStartInfo(explorer, "\"" + vault + "\"") { UseShellExecute = false });
            }
            catch (Exception e) { Notice(e.Message); }
        }

        private async void Save()
        {
            await Run(T("正在备份并复核副本…","Saving and verifying a new backup…"), async () => {
                await Task.Run(() => store.Backup(active));
                var result = await Task.Run(() => store.Inspect(active.Target));
                Present(result, demo);
                Notice(T("备份已创建，副本与原文件一致。","Backup created and verified."));
            });
        }

        private async void Restore(Record copy)
        {
            string note = T("恢复到以下位置？","Restore to this location?") + "\n\n" + active.Target + "\n\n" +
                T("备份时间  ","Backup  ") + copy.Date.ToString("yyyy-MM-dd HH:mm:ss") +
                "\nSHA-256  " + copy.Digest + "\n\n";
            if (copy.Legacy) note += T("旧版 .bak 没有原始校验记录，请确认来源可信。","Legacy .bak has no saved checksum. Confirm its origin.") + "\n" + copy.Source + "\n\n";
            note += active.Current == null ? T("当前文件缺失，将重新创建。","The missing file will be recreated.") :
                T("将先保留当前版本，再替换文件并重新校验。","A safety copy will be saved before replacing and rechecking this file.");
            if (active.Current != null && !active.Current.Restorable)
                note += "\n" + T("当前版本签名未通过，保留的副本不能在此工具中恢复。","This app cannot restore the current unsigned or unverified program from its safety copy.");
            if (MessageBox.Show(Window, note, T("确认恢复","Confirm restore"), MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            await Run(T("正在核验备份并恢复…","Verifying backup and restoring…"), async () => {
                await Task.Run(() => store.Restore(active, copy));
                var result = await Task.Run(() => store.Inspect(active.Target));
                Present(result, demo, true);
            });
        }

        // The optional sample is isolated from both the real library and user files.
        private async void Sample()
        {
            await Run(T("正在准备临时示例…","Preparing a temporary example…"), async () => {
                RemoveSample();
                demoFolder = Path.Combine(Path.GetTempPath(), "AuditDemo-" + Guid.NewGuid().ToString("N"));
                var sample = new Store(Path.Combine(demoFolder, "Backups"));
                var result = await Task.Run(() => {
                    Directory.CreateDirectory(demoFolder);
                    string path = Path.Combine(demoFolder, "Design brief.txt");
                    File.WriteAllText(path, "Sample draft 1\n");
                    sample.Backup(sample.Inspect(path));
                    File.WriteAllText(path, "Sample draft 2 - revised\n");
                    return sample.Inspect(path);
                });
                store = sample;
                Present(result, true);
            });
        }

        private void RemoveSample()
        {
            if (demoFolder == null) return;
            try
            {
                var folder = new DirectoryInfo(demoFolder);
                if (folder.Exists && folder.Parent.FullName.TrimEnd('\\').Equals(Path.GetTempPath().TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(folder.Name, "^AuditDemo-[0-9a-f]{32}$") &&
                    (folder.Attributes & FileAttributes.ReparsePoint) == 0) folder.Delete(true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            demoFolder = null;
        }

        internal void Present(Inspection result, bool example, bool justRestored = false)
        {
            active = result;
            demo = example;
            restored = justRestored;
            if (!demo) store = files;
            Get<DockPanel>("MatchPanel").Visibility = Visibility.Collapsed;
            Get<TextBox>("Input").Clear();
            Get<ScrollViewer>("Scroll").ScrollToTop();
            Render();
        }

        private void Compare()
        {
            string value = Get<TextBox>("Input").Text.Trim();
            bool valid = Regex.IsMatch(value, @"\A[0-9a-fA-F]{64}\z");
            bool match = valid && active != null && active.Current != null &&
                String.Equals(active.Current.Digest, value, StringComparison.OrdinalIgnoreCase);
            var status = Label("MatchStatus");
            status.Text = !valid ? T("输入 64 位 SHA-256","Enter 64 hex digits") :
                match ? T("指纹一致","Match") : T("指纹不同","Mismatch");
            status.Foreground = Ink(!valid ? "#64708C" : match ? "#07755F" : "#B03C36");
        }


        private static TextBlock Text(string value, int size, string color, bool bold)
        {
            return new TextBlock { Text = value, FontSize = size, Foreground = Ink(color),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        }

        private static Border Icon(string glyph, string background, string foreground)
        {
            var mark = Text(glyph, 19, foreground, false);
            mark.FontFamily = new FontFamily("Segoe MDL2 Assets");
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            return new Border { Child = mark, Background = Ink(background), CornerRadius = new CornerRadius(10),
                Width = 38, Height = 38, Margin = new Thickness(0,0,14,0), VerticalAlignment = VerticalAlignment.Center };
        }

        private static Border Tag(string value, string background, string foreground)
        {
            return new Border { Background = Ink(background), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10,5,10,5), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10,0,16,0), Child = Text(value,12,foreground,true) };
        }

        private static Button SmallButton(string caption, Action action)
        {
            var button = new Button { Content = caption, Padding = new Thickness(14,7,14,7), FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center, Foreground = Ink("#3D50C8") };
            button.Click += (s,e) => action();
            return button;
        }

        private void Row(Border glyph, string title, string sub, string tip, Border tag, Button action)
        {
            var rows = Get<StackPanel>("Rows");
            var row = new DockPanel();
            var group = new StackPanel { VerticalAlignment = VerticalAlignment.Center, ToolTip = tip };
            group.Children.Add(Text(title,14,"#202C47",true));
            var detail = Text(sub,12,"#64708C",false);
            detail.Margin = new Thickness(0,4,0,0);
            group.Children.Add(detail);
            if (action != null) { DockPanel.SetDock(action, Dock.Right); row.Children.Add(action); }
            if (tag != null) { DockPanel.SetDock(tag, Dock.Right); row.Children.Add(tag); }
            row.Children.Add(glyph);
            row.Children.Add(group);
            rows.Children.Add(new Border { Child = row, BorderThickness = new Thickness(0,rows.Children.Count == 0 ? 0 : 1,0,0),
                BorderBrush = Ink("#E7EBF3"), Padding = new Thickness(20,14,20,14) });
        }

        private void HomeRows()
        {
            Label("Kicker").Text = T("本地文件检测","LOCAL FILE INSPECTION");
            Label("FileTitle").Text = T("检查文件，留好每个版本","Check a file. Keep its history.");
            Label("Subtitle").Text = T("把文件拖进窗口，核对数字签名和历史备份。","Drop a file here to check its signature and compare backups.");
            Label("Subtitle").ToolTip = null;
            Label("Section").Text = recent.Count == 0 ? T("第一次使用","Getting started") :
                T("备份库","Backup library") + "  ·  " + recent.Count;
            Label("Hint").Text = T("也能识别原文件旁的 .bak 和带版本号的 .bak 备份。","Also detects adjacent .bak files with or without a four-part version.");
            if (recent.Count == 0)
            {
                Row(Icon("\uE721","#E9EDFF","#455BD5"),T("检测文件","Inspect a file"),
                    T("计算 SHA-256，检查程序签名，看看文件和备份是否一致。","Read the SHA-256, check program signatures and see if a file has changed."),null,null,null);
                Row(Icon("\uE896","#E1F6F2","#0C8476"),T("保存备份","Create a backup"),
                    T("每次都保存独立副本，写完后核对内容，不覆盖旧版本。","Each backup is a new, verified copy. Earlier versions are kept."),null,null,null);
                Row(Icon("\uE81C","#F2EBFF","#8154CF"),T("恢复指定版本","Restore a version"),
                    T("先保留当前版本，再从历史记录中恢复。原文件丢失时也能找回。","A safety copy is saved before replacement. Missing files can also be recovered."),null,null,null);
            }
            foreach (var path in recent)
            {
                string selected = path;
                Row(Icon("\uE8B7","#E9EDFF","#455BD5"),Path.GetFileName(path),path,path,null,
                    SmallButton(T("查看版本","View history"), () => Scan(selected,false)));
            }
            Notice(T("就绪    ·    Ctrl + O 选择文件","Ready    ·    Ctrl + O to choose a file"));
        }

        private void VersionRow(Record copy, Record current)
        {
            string kind = copy.Legacy ? T("旧版 .bak","Legacy .bak") :
                copy.Automatic ? T("恢复前留存","Safety copy") : T("手动备份","Backup");
            bool same = current != null && current.Digest == copy.Digest;
            string state = copy.Damaged ? T("副本损坏","Damaged") :
                !copy.Restorable ? T("签名未通过","Unverified") :
                same ? T("内容相同","Identical") : current == null ? T("文件缺失","File missing") : T("内容不同","Different");
            bool blocked = !copy.Restorable;
            var tag = Tag(state, blocked ? "#FFF0ED" : same ? "#E1F6F2" : "#FFF2DE",
                blocked ? "#AB3232" : same ? "#08715E" : "#93540E");
            var action = SmallButton(T("恢复此版本","Restore"), () => Restore(copy));
            action.IsEnabled = !blocked && !same;
            action.ToolTip = blocked ? T("损坏的副本或签名未通过的程序不能恢复。","Damaged copies and unverified programs cannot be restored.") :
                same ? T("当前版本与此备份相同。","File already matches.") : copy.Source;
            ToolTipService.SetShowOnDisabled(action,true);
            string title = copy.Date.ToString("yyyy-MM-dd  HH:mm:ss") + "     " + kind;
            string sub = Bytes(copy.Length) + "   ·   SHA-256  " + copy.Digest.Substring(0,16) + "…";
            Row(Icon(copy.Automatic ? "\uE81C" : "\uE7B8","#E9EDFF","#455BD5"), title,sub,
                copy.Source + "\nSHA-256  " + copy.Digest,tag,action);
        }

        private void FileRows()
        {
            var current = active.Current;
            var latest = active.Copies.FirstOrDefault(r => !r.Damaged);
            bool different = current != null && latest != null && current.Digest != latest.Digest;
            string status = restored ? T("已恢复并校验","Restored and verified") :
                current == null ? T("原文件缺失","File missing") :
                latest == null ? T("尚无可比对的备份","No backup to compare") :
                different ? T("与最近备份不同","Different from last backup") : T("与最近备份相同","Matches last backup");
            Label("Kicker").Text = (demo ? T("示例文件    /    ","DEMO    /    ") : "") + status;
            Get<System.Windows.Shapes.Ellipse>("Dot").Fill = Ink(restored ? "#64E4CE" : current == null || different ? "#FFD18F" :
                latest == null ? "#A7C6FF" : "#64E4CE");
            Label("FileTitle").Text = Path.GetFileName(active.Target);
            Label("Subtitle").Text = !demo ? active.Target : restored ?
                T("恢复前的文件已保留，选它就能回到刚才的版本。","Restore the safety copy to return to the previous version.") :
                T("试着恢复下方的旧版本，真实文件不会受影响。","Try restoring a version below using this temporary file.");
            Label("Subtitle").ToolTip = active.Target;
            Button("Action").IsEnabled = current != null;
            Label("Section").Text = T("备份历史","Version history") + "  ·  " + active.Copies.Count;
            Label("Size").Text = current == null ? "" : Bytes(current.Length) + "    ·    " +
                T("修改于 ","Modified ") + current.Date.ToString("yyyy-MM-dd HH:mm:ss");
            string signing = current == null ? T("请从下方选择备份进行恢复。","Select a backup below to recover the file.") :
                !current.RequiresTrust ? T("普通文件  ·  仅核对内容指纹","Data file  ·  Content comparison only") :
                current.Trust == 0 ? T("Windows 数字签名验证通过","Windows signature verified") :
                current.Trust == 0x80096010 ? T("签名摘要不匹配","Signature digest mismatch") :
                current.Trust == 0x800B0100 ? T("未检测到可验证的签名","No verifiable signature") :
                T("签名无法验证","Signature unverified") + "  ·  0x" + current.Trust.ToString("X8");
            Label("Signature").Text = signing;
            Label("Signature").Foreground = Ink(current == null || !current.RequiresTrust ? "#34415E" :
                current.Trust == 0 ? "#147766" : "#A45519");
            Label("Signature").ToolTip = T("使用 Windows 本机信任信息，不在线查询证书吊销状态。","Uses local Windows trust data, without online revocation checks.");
            Label("Hash").Text = current == null ? "—" : current.Digest;
            Label("Hash").ToolTip = Label("Hash").Text;
            Button("Copy").IsEnabled = Button("Check").IsEnabled = current != null;
            foreach (var copy in active.Copies) VersionRow(copy,current);
            if (active.Copies.Count == 0) Row(Icon("\uE8B7","#E9EDFF","#455BD5"),
                T("还没有可显示的备份","No backups to display"),
                T("确认当前文件来源可信后，点击「创建备份」保留这一版。","If you trust this file, select Create backup to save a copy."),null,null,null);
            string hint = T("文件不同也可能是正常更新。程序类备份必须通过 Windows 签名验证才能恢复。","Updates can change files. Program backups need a verified Windows signature to restore.");
            if (active.Unreadable > 0) hint = active.Unreadable + T(" 份备份无法读取。  "," unreadable backups.  ") + hint;
            if (active.Copies.Any(c => c.Legacy)) hint += T("  旧版 .bak 无原始校验记录。","  Legacy .bak files have no stored digest.");
            Label("Hint").Text = hint;
            Notice(demo ? T("示例模式    ·    临时记录在退出时清理","Sample mode    ·    Temporary history is cleared on exit") :
                restored ? T("已恢复所选版本，写回校验通过。","Selected version restored and verified.") :
                T("检测完成    ·    F5 重新检测","Inspection complete    ·    F5 to rescan"));
            Compare();
        }

        private void Render()
        {
            bool home = active == null;
            Label("OpenText").Text = T("选择文件","Open file");
            Button("Open").Visibility = Visible(!home);
            Button("Library").Visibility = Visible(!home);
            Label("LibraryText").Text = T("备份库","Library");
            Button("Language").Content = T("English","中文");
            Label("ActionText").Text = home ? T("选择文件","Choose file") : T("创建备份","Create backup");
            Label("SecondText").Text = home ? T("体验示例","Try a sample") : T("重新检测","Rescan");
            Label("ActionGlyph").Text = home ? "\uE8E5" : "\uE896";
            Label("SecondGlyph").Text = home ? "\uE768" : "\uE72C";
            Label("Privacy").Text = T("仅在本机处理","Local processing");
            Button("Action").IsEnabled = true;
            Button("Location").Content = T("打开备份文件夹","Open backup folder");
            Button("Location").Visibility = Visible(!demo && Directory.Exists(vault));
            Button("Copy").Content = T("复制","Copy");
            Button("Check").Content = T("比对校验值","Compare hash");
            Button("Check").ToolTip = T("粘贴可信来源给出的 SHA-256。","Paste a SHA-256 from a trusted source.");
            Get<Border>("Facts").Visibility = Visible(!home);
            Get<System.Windows.Shapes.Ellipse>("Dot").Fill = Ink("#64E4CE");
            Get<StackPanel>("Rows").Children.Clear();
            if (home) HomeRows(); else FileRows();
        }
    }
}
