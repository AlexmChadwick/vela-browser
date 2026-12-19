using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;

namespace Orion
{
    public class OrionTabViewItem : TabViewItem
    {
        /// <summary>
        /// Shows an indeterminate ProgressRing in the icon slot. TabViewItem's
        /// template has no loading state, so the ring is inserted beside the
        /// icon box; IconSource is expected to be null while this is true.
        /// </summary>
        public static readonly DependencyProperty IsLoadingProperty = DependencyProperty.Register(
            nameof(IsLoading), typeof(bool), typeof(OrionTabViewItem),
            new PropertyMetadata(false, (d, _) => ((OrionTabViewItem)d).UpdateLoadingRing()));

        public bool IsLoading
        {
            get => (bool)GetValue(IsLoadingProperty);
            set => SetValue(IsLoadingProperty, value);
        }

        private ProgressRing? _loadingRing;

        /// <summary>
        /// Shows the audio indicator button (speaker while playing, muted
        /// icon when muted) at the tab's trailing edge.
        /// </summary>
        public static readonly DependencyProperty ShowsAudioIndicatorProperty = DependencyProperty.Register(
            nameof(ShowsAudioIndicator), typeof(bool), typeof(OrionTabViewItem),
            new PropertyMetadata(false, (d, _) => ((OrionTabViewItem)d).UpdateAudioButton()));

        public bool ShowsAudioIndicator
        {
            get => (bool)GetValue(ShowsAudioIndicatorProperty);
            set => SetValue(ShowsAudioIndicatorProperty, value);
        }

        public static readonly DependencyProperty AudioGlyphProperty = DependencyProperty.Register(
            nameof(AudioGlyph), typeof(string), typeof(OrionTabViewItem),
            new PropertyMetadata("\uE767", (d, _) => ((OrionTabViewItem)d).UpdateAudioButton()));

        /// <summary>Segoe MDL2 glyph shown by the audio indicator.</summary>
        public string AudioGlyph
        {
            get => (string)GetValue(AudioGlyphProperty);
            set => SetValue(AudioGlyphProperty, value);
        }

        public static readonly DependencyProperty AudioToolTipProperty = DependencyProperty.Register(
            nameof(AudioToolTip), typeof(string), typeof(OrionTabViewItem),
            new PropertyMetadata("", (d, _) => ((OrionTabViewItem)d).UpdateAudioButton()));

        public string AudioToolTip
        {
            get => (string)GetValue(AudioToolTipProperty);
            set => SetValue(AudioToolTipProperty, value);
        }

        /// <summary>The audio indicator button was clicked (toggles mute).</summary>
        public event EventHandler? AudioIndicatorClick;

        private Button? _audioButton;
        private FontIcon? _audioIcon;

        public OrionTabViewItem()
        {
            var opaque = (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"];
            Resources["TabViewItemHeaderCloseButtonBackground"] = opaque;
            Resources["TabViewItemHeaderPointerOverCloseButtonBackground"] = opaque;
            Resources["TabViewItemHeaderSelectedCloseButtonBackground"] = opaque;
            Resources["TabViewItemHeaderPressedCloseButtonBackground"] = opaque;
            Resources["TabViewItemHeaderCloseButtonBackgroundPointerOver"] = opaque;
            Resources["TabViewItemHeaderCloseButtonBackgroundPressed"] = opaque;
            Resources["TabViewItemHeaderCloseButtonWidth"] = 20.0;
            Resources["TabViewItemHeaderCloseButtonHeight"] = 20.0;
        }

        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            if (GetTemplateChild("TabContainer") is Grid container
                && GetTemplateChild("IconBox") is FrameworkElement iconBox)
            {
                // Placed like IconBox (column 0), which the NoIcon state
                // collapses while loading. Kept collapsed while idle: a
                // collapsed control does not expand its template.
                _loadingRing = new ProgressRing
                {
                    Width = iconBox.MaxWidth,
                    Height = iconBox.MaxHeight,
                    Margin = iconBox.Margin,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                container.Children.Add(_loadingRing);
                UpdateLoadingRing();

                // Own trailing column: the close button overlays columns 0-1
                // (see below), so the indicator never sits under it.
                container.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                _audioIcon = new FontIcon
                {
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 11,
                    Glyph = AudioGlyph,
                };
                _audioButton = new Button
                {
                    Width = 20,
                    Height = 20,
                    Padding = new Thickness(0),
                    Margin = new Thickness(2, 0, 0, 0),
                    BorderThickness = new Thickness(0),
                    Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
                    CornerRadius = new CornerRadius(4),
                    VerticalAlignment = VerticalAlignment.Center,
                    Content = _audioIcon,
                    Visibility = Visibility.Collapsed,
                };
                _audioButton.Click += (_, _) => AudioIndicatorClick?.Invoke(this, EventArgs.Empty);
                Grid.SetColumn(_audioButton, container.ColumnDefinitions.Count - 1);
                container.Children.Add(_audioButton);
                UpdateAudioButton();
            }

            if (GetTemplateChild("CloseButton") is not FrameworkElement closeButton)
                return;

            Grid.SetColumn(closeButton, 0);
            Grid.SetColumnSpan(closeButton, 2);
            closeButton.HorizontalAlignment = HorizontalAlignment.Right;

            closeButton.Opacity = 0;
            closeButton.IsHitTestVisible = false;
            PointerEntered += (_, _) =>
            {
                closeButton.Opacity = 1;
                closeButton.IsHitTestVisible = true;
            };
            PointerExited += (_, _) =>
            {
                closeButton.Opacity = 0;
                closeButton.IsHitTestVisible = false;
            };
        }

        private void UpdateAudioButton()
        {
            if (_audioButton == null || _audioIcon == null)
                return;
            _audioIcon.Glyph = AudioGlyph;
            ToolTipService.SetToolTip(_audioButton, AudioToolTip);
            _audioButton.Visibility = ShowsAudioIndicator ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateLoadingRing()
        {
            if (_loadingRing == null)
                return;
            _loadingRing.IsActive = IsLoading;
            _loadingRing.Visibility = IsLoading ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
