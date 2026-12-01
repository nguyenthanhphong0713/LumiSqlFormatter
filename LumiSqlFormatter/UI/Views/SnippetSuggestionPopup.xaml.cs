using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Input;
using LumiSqlFormatter.Models;
using LumiSqlFormatter.Services;

namespace LumiSqlFormatter.UI.Views
{
    public partial class SnippetSuggestionPopup : UserControl
    {
        public event Action<SnippetItem> SnippetSelected;

        public SnippetItem SelectedItem
        {
            get => SuggestionsList.SelectedItem as SnippetItem;
            set
            {
                SuggestionsList.SelectedItem = value;
                if (value != null)
                {
                    SuggestionsList.ScrollIntoView(value);
                }
            }
        }

        public SnippetSuggestionPopup()
        {
            InitializeComponent();

            SuggestionsList.MouseDoubleClick += (s, e) =>
            {
                if (SelectedItem != null)
                {
                    SnippetSelected?.Invoke(SelectedItem);
                }
            };
        }

        public void SetSuggestions(IReadOnlyList<SnippetItem> items)
        {
            ApplyTheme(SettingsService.Instance?.Settings?.SnippetTheme ?? SnippetTheme.Dark);
            SuggestionsList.ItemsSource = items;
            if (items != null && items.Count > 0)
            {
                SuggestionsList.SelectedIndex = 0;
            }
            else
            {
                PreviewBox.Text = string.Empty;
            }
        }

        public void ApplyTheme(SnippetTheme theme)
        {
            if (theme == SnippetTheme.Light)
            {
                MainBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 255, 255));
                MainBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225));
                HeaderBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 120, 212));
                HeaderTitle.Foreground = System.Windows.Media.Brushes.White;
                HeaderHint.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(219, 234, 254));

                SuggestionsList.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 250, 252));
                SuggestionsList.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));
                SuggestionsList.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240));
                SuggestionsList.Tag = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85));

                PreviewContainer.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 255, 255));
                PreviewLabel.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(100, 116, 139));
                PreviewBox.Background = System.Windows.Media.Brushes.Transparent;
                PreviewBox.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42));
            }
            else
            {
                MainBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 30, 30));
                MainBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85));
                HeaderBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 120, 212));
                HeaderTitle.Foreground = System.Windows.Media.Brushes.White;
                HeaderHint.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(219, 234, 254));

                SuggestionsList.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 37, 38));
                SuggestionsList.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(241, 245, 249));
                SuggestionsList.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85));
                SuggestionsList.Tag = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225));

                PreviewContainer.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 30, 30));
                PreviewLabel.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184));
                PreviewBox.Background = System.Windows.Media.Brushes.Transparent;
                PreviewBox.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240));
            }
        }

        public void SelectNext()
        {
            if (SuggestionsList.Items.Count == 0)
                return;

            int next = (SuggestionsList.SelectedIndex + 1) % SuggestionsList.Items.Count;
            SuggestionsList.SelectedIndex = next;
            SuggestionsList.ScrollIntoView(SuggestionsList.SelectedItem);
        }

        public void SelectPrevious()
        {
            if (SuggestionsList.Items.Count == 0)
                return;

            int prev = SuggestionsList.SelectedIndex - 1;
            if (prev < 0)
                prev = SuggestionsList.Items.Count - 1;

            SuggestionsList.SelectedIndex = prev;
            SuggestionsList.ScrollIntoView(SuggestionsList.SelectedItem);
        }

        private void SuggestionsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SelectedItem != null)
            {
                PreviewBox.Text = SelectedItem.Template ?? string.Empty;
            }
            else
            {
                PreviewBox.Text = string.Empty;
            }
        }
    }
}
