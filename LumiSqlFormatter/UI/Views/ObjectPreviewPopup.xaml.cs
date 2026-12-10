using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using LumiSqlFormatter.Models;
using LumiSqlFormatter.Services;

namespace LumiSqlFormatter.UI.Views
{
    public partial class ObjectPreviewPopup : UserControl
    {
        public event EventHandler RefreshRequested;
        public event EventHandler OpenInNewTabRequested;
        public event EventHandler InsertAtTopRequested;
        public event EventHandler CloseRequested;

        public DatabaseObjectInfo CurrentObject { get; private set; }
        private string _rawDefinition = string.Empty;
        private bool _isDark = true;

        private static readonly Regex SqlTokenRegex = new Regex(
            @"(?<comment>--[^\r\n]*)" +
            @"|(?<string>'([^']|'')*')" +
            @"|(?<bracket>\[[^\]]*\])" +
            @"|(?<number>\b\d+(\.\d+)?\b)" +
            @"|(?<word>[A-Za-z_@#][A-Za-z0-9_@#]*)" +
            @"|(?<other>[^\sA-Za-z0-9_@#]+)",
            RegexOptions.Compiled);

        public ObjectPreviewPopup()
        {
            InitializeComponent();
        }

        public void SetLoading(DatabaseObjectInfo obj, SnippetTheme theme)
        {
            CurrentObject = obj;
            ApplyTheme(theme, obj);

            ObjectNameText.Text = $"[{obj.Schema}].[{obj.Name}]";
            TypeBadgeText.Text = obj.TypeBadge;
            SummaryText.Text = $"{obj.TypeDisplayName} • Đang tải từ database...";
            SourceStatusText.Text = "Loading...";
            RefreshButton.IsEnabled = false;
            NewTabButton.IsEnabled = false;
            InsertTopButton.IsEnabled = false;
            _rawDefinition = string.Empty;
            SetSqlDocument("-- Đang tải nội dung đối tượng từ SQL Server...");
        }

        public void SetPreviewResult(DatabaseObjectInfo obj, DatabaseMetadataCacheService.ObjectPreviewResult result, SnippetTheme theme)
        {
            CurrentObject = obj;
            ApplyTheme(theme, obj);
            RefreshButton.IsEnabled = true;
            NewTabButton.IsEnabled = true;
            InsertTopButton.IsEnabled = true;

            ObjectNameText.Text = $"[{obj.Schema}].[{obj.Name}]";
            TypeBadgeText.Text = obj.TypeBadge;

            if (result != null && result.Success)
            {
                _rawDefinition = result.Definition ?? string.Empty;
                SetSqlDocument(_rawDefinition);
                SummaryText.Text = string.IsNullOrEmpty(result.Summary) ? obj.TypeDisplayName : result.Summary;

                string timePart = result.FetchedAt.HasValue ? result.FetchedAt.Value.ToString("HH:mm:ss") : "";
                SourceStatusText.Text = result.FromCache
                    ? $"Cached ({timePart}) • Bấm Refresh để lấy mới"
                    : $"Live DB ({timePart}) • Esc để đóng";
            }
            else
            {
                string err = result?.ErrorMessage ?? "Không thể tải định nghĩa đối tượng.";
                _rawDefinition = $"-- {err}";
                SetSqlDocument(_rawDefinition);
                SummaryText.Text = obj.TypeDisplayName;
                SourceStatusText.Text = "Lỗi truy vấn • Thử Refresh lại";
            }
        }

        public void ApplyTheme(SnippetTheme theme, DatabaseObjectInfo obj = null)
        {
            _isDark = theme != SnippetTheme.Light;

            if (_isDark)
            {
                MainBorder.Background = new SolidColorBrush(Color.FromRgb(30, 30, 30));
                MainBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85));
                HeaderBorder.Background = new SolidColorBrush(Color.FromRgb(37, 37, 38));
                HeaderBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85));
                ObjectNameText.Foreground = new SolidColorBrush(Color.FromRgb(248, 250, 252));
                PreviewRichTextBox.Background = new SolidColorBrush(Color.FromRgb(30, 30, 30));
                PreviewRichTextBox.Foreground = new SolidColorBrush(Color.FromRgb(212, 212, 212));
                FooterBorder.Background = new SolidColorBrush(Color.FromRgb(37, 37, 38));
                FooterBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85));
                SummaryText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
                SourceStatusText.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            }
            else
            {
                MainBorder.Background = Brushes.White;
                MainBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225));
                HeaderBorder.Background = new SolidColorBrush(Color.FromRgb(248, 250, 252));
                HeaderBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240));
                ObjectNameText.Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42));
                PreviewRichTextBox.Background = Brushes.White;
                PreviewRichTextBox.Foreground = new SolidColorBrush(Color.FromRgb(30, 30, 30));
                FooterBorder.Background = new SolidColorBrush(Color.FromRgb(248, 250, 252));
                FooterBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240));
                SummaryText.Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105));
                SourceStatusText.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            }

            if (obj != null)
            {
                switch (obj.Kind)
                {
                    case DatabaseObjectKind.Procedure:
                        TypeBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(0, 120, 212));
                        break;
                    case DatabaseObjectKind.Function:
                        TypeBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(124, 58, 237));
                        break;
                    case DatabaseObjectKind.Table:
                        TypeBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(13, 148, 136));
                        break;
                    case DatabaseObjectKind.View:
                        TypeBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(217, 119, 6));
                        break;
                }
            }
        }

        private void SetSqlDocument(string sql)
        {
            var doc = new FlowDocument
            {
                PagePadding = new Thickness(0),
                Background = Brushes.Transparent
            };

            var defaultBrush = new SolidColorBrush(_isDark ? Color.FromRgb(212, 212, 212) : Color.FromRgb(30, 30, 30));
            var commentBrush = new SolidColorBrush(_isDark ? Color.FromRgb(106, 153, 85) : Color.FromRgb(0, 128, 0));
            var stringBrush = new SolidColorBrush(_isDark ? Color.FromRgb(206, 145, 120) : Color.FromRgb(163, 21, 21));
            var keywordBrush = new SolidColorBrush(_isDark ? Color.FromRgb(86, 156, 214) : Color.FromRgb(0, 0, 255));
            var dataTypeBrush = new SolidColorBrush(_isDark ? Color.FromRgb(78, 201, 176) : Color.FromRgb(38, 127, 153));
            var functionBrush = new SolidColorBrush(_isDark ? Color.FromRgb(220, 220, 170) : Color.FromRgb(121, 94, 38));
            var numberBrush = new SolidColorBrush(_isDark ? Color.FromRgb(181, 206, 168) : Color.FromRgb(9, 134, 88));
            var bracketBrush = new SolidColorBrush(_isDark ? Color.FromRgb(200, 220, 240) : Color.FromRgb(15, 23, 42));

            defaultBrush.Freeze();
            commentBrush.Freeze();
            stringBrush.Freeze();
            keywordBrush.Freeze();
            dataTypeBrush.Freeze();
            functionBrush.Freeze();
            numberBrush.Freeze();
            bracketBrush.Freeze();

            var paragraph = new Paragraph { Margin = new Thickness(0), LineHeight = 19 };
            if (!string.IsNullOrEmpty(sql))
            {
                string[] lines = sql.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.TrimStart().StartsWith("--"))
                    {
                        paragraph.Inlines.Add(new Run(line) { Foreground = commentBrush });
                    }
                    else
                    {
                        int lastIndex = 0;
                        foreach (Match match in SqlTokenRegex.Matches(line))
                        {
                            if (match.Index > lastIndex)
                            {
                                paragraph.Inlines.Add(new Run(line.Substring(lastIndex, match.Index - lastIndex)) { Foreground = defaultBrush });
                            }

                            string value = match.Value;
                            if (match.Groups["comment"].Success)
                                paragraph.Inlines.Add(new Run(value) { Foreground = commentBrush });
                            else if (match.Groups["string"].Success)
                                paragraph.Inlines.Add(new Run(value) { Foreground = stringBrush });
                            else if (match.Groups["bracket"].Success)
                                paragraph.Inlines.Add(new Run(value) { Foreground = bracketBrush });
                            else if (match.Groups["number"].Success)
                                paragraph.Inlines.Add(new Run(value) { Foreground = numberBrush });
                            else if (match.Groups["word"].Success && SqlTokenParsingService.Instance.TryGetWordInfo(value, out var cat, out _))
                            {
                                switch (cat)
                                {
                                    case SqlWordCategory.ReservedKeyword:
                                        paragraph.Inlines.Add(new Run(value) { Foreground = keywordBrush, FontWeight = FontWeights.SemiBold });
                                        break;
                                    case SqlWordCategory.DataType:
                                        paragraph.Inlines.Add(new Run(value) { Foreground = dataTypeBrush });
                                        break;
                                    case SqlWordCategory.BuiltInFunction:
                                        paragraph.Inlines.Add(new Run(value) { Foreground = functionBrush });
                                        break;
                                    default:
                                        paragraph.Inlines.Add(new Run(value) { Foreground = defaultBrush });
                                        break;
                                }
                            }
                            else
                            {
                                paragraph.Inlines.Add(new Run(value) { Foreground = defaultBrush });
                            }

                            lastIndex = match.Index + match.Length;
                        }

                        if (lastIndex < line.Length)
                        {
                            paragraph.Inlines.Add(new Run(line.Substring(lastIndex)) { Foreground = defaultBrush });
                        }
                    }

                    if (i < lines.Length - 1)
                    {
                        paragraph.Inlines.Add(new LineBreak());
                    }
                }
            }

            doc.Blocks.Add(paragraph);
            PreviewRichTextBox.Document = doc;
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            RefreshRequested?.Invoke(this, EventArgs.Empty);
        }

        private void NewTabButton_Click(object sender, RoutedEventArgs e)
        {
            OpenInNewTabRequested?.Invoke(this, EventArgs.Empty);
        }

        private void InsertTopButton_Click(object sender, RoutedEventArgs e)
        {
            InsertAtTopRequested?.Invoke(this, EventArgs.Empty);
        }

        private void CopyButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!string.IsNullOrEmpty(_rawDefinition))
                {
                    Clipboard.SetText(_rawDefinition);
                    SourceStatusText.Text = "Đã sao chép vào Clipboard!";
                }
            }
            catch { }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
