using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using System;
using System.Collections.Generic;

namespace Orion
{
    /// <summary>
    /// The address-bar suggestion dropdown (see OmniboxPopup.xaml). Purely a
    /// view: the owner supplies rows and the selected index, and is told when a
    /// row is clicked. It never takes keyboard focus.
    /// </summary>
    public sealed partial class OmniboxPopup : UserControl
    {
        public event Action<OmniboxSuggestion>? RowInvoked;

        /// <summary>The pointer is over the dropdown (the address box loses focus when it is clicked).</summary>
        public bool IsPointerOver { get; private set; }

        /// <summary>A click landed on the dropdown but not on a row.</summary>
        public event Action? BackgroundClicked;

        private FrameworkElement? _anchor;
        private bool _updating;

        public bool IsOpen => DropdownPopup.IsOpen;

        public OmniboxPopup() => InitializeComponent();

        public static Visibility DetailVisibility(string detail) =>
            string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;

        /// <summary>Shows or refreshes the dropdown under the anchor, as wide as the anchor.</summary>
        public void Show(FrameworkElement anchor, IReadOnlyList<OmniboxSuggestion> rows, int selectedIndex)
        {
            if (_anchor != anchor)
            {
                _anchor?.SizeChanged -= OnAnchorSizeChanged;
                _anchor = anchor;
                anchor.SizeChanged += OnAnchorSizeChanged;
            }

            DropdownBorder.Width = Math.Max(320, anchor.ActualWidth);
            SetRows(rows, selectedIndex);

            if (!DropdownPopup.IsOpen)
            {
                DropdownPopup.XamlRoot = anchor.XamlRoot;
                DropdownPopup.PlacementTarget = anchor;
                DropdownPopup.DesiredPlacement = PopupPlacementMode.BottomEdgeAlignedLeft;
                DropdownPopup.IsOpen = true;
            }
        }

        /// <summary>Replaces the rows and selection of an open (or about to open) dropdown.</summary>
        public void SetRows(IReadOnlyList<OmniboxSuggestion> rows, int selectedIndex)
        {
            _updating = true;
            try
            {
                // A concrete List: ItemsSource needs an IList/IEnumerable the WinRT projection understands.
                RowsList.ItemsSource = new List<OmniboxSuggestion>(rows);
                RowsList.SelectedIndex = selectedIndex >= 0 && selectedIndex < rows.Count ? selectedIndex : -1;
            }
            finally
            {
                _updating = false;
            }
        }

        /// <summary>Moves only the highlight.</summary>
        public void SetSelectedIndex(int index)
        {
            _updating = true;
            try
            {
                RowsList.SelectedIndex = index;
                if (index >= 0 && index < RowsList.Items.Count)
                    RowsList.ScrollIntoView(RowsList.Items[index]);
            }
            finally
            {
                _updating = false;
            }
        }

        public void Close()
        {
            IsPointerOver = false;
            if (DropdownPopup.IsOpen)
                DropdownPopup.IsOpen = false;
            _anchor?.SizeChanged -= OnAnchorSizeChanged;
            _anchor = null;
            RowsList.ItemsSource = null;
        }

        private void OnAnchorSizeChanged(object sender, SizeChangedEventArgs e) =>
            DropdownBorder.Width = Math.Max(320, e.NewSize.Width);

        private void RowsList_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (!_updating && e.ClickedItem is OmniboxSuggestion row)
                RowInvoked?.Invoke(row);
        }

        // Keep rows out of the tab order and give them a compact height; the
        // address box owns keyboard focus.
        private void RowsList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
        {
            if (args.ItemContainer is ListViewItem item)
            {
                item.IsTabStop = false;
                item.AllowFocusOnInteraction = false;
                item.MinHeight = 36;
            }
        }

        private void DropdownBorder_PointerEntered(object sender, PointerRoutedEventArgs e) => IsPointerOver = true;

        private void DropdownBorder_PointerExited(object sender, PointerRoutedEventArgs e) => IsPointerOver = false;

        private void DropdownBorder_PointerReleased(object sender, PointerRoutedEventArgs e) => BackgroundClicked?.Invoke();
    }
}
