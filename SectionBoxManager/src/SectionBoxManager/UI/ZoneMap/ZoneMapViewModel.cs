using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using SectionBoxManager.UI.ZoneNavigator;

namespace SectionBoxManager.UI.ZoneMap
{
    /// <summary>
    /// View-model for the Zone Map dockable pane.
    ///
    /// Does NOT own zone data - it composes over the list pane's
    /// <see cref="NavigatorViewModel"/> (the process-wide singleton on
    /// <c>App.NavigatorViewModel</c>). Subscribes to its
    /// <c>Zones.CollectionChanged</c> and <c>PropertyChanged</c> events so
    /// the map rebuilds its items when the preset changes, the level
    /// filter changes, or the user selects a zone from either surface.
    ///
    /// Map-local state: <see cref="SelectedColorMode"/>, the map items
    /// collection, and the <see cref="Transform"/>. Everything else is
    /// shared via the navigator VM.
    /// </summary>
    public class ZoneMapViewModel : INotifyPropertyChanged
    {
        private readonly NavigatorViewModel _navigator;

        public ObservableCollection<ZoneMapItemViewModel> MapItems { get; } = new();

        public MapTransform Transform { get; } = new();

        public NavigatorViewModel Navigator => _navigator;

        public Array ColorModes => Enum.GetValues(typeof(ColorMode));

        private ColorMode _selectedColorMode = ColorMode.ClashHeatmap;
        public ColorMode SelectedColorMode
        {
            get => _selectedColorMode;
            set
            {
                if (_selectedColorMode == value) return;
                _selectedColorMode = value;
                OnPropertyChanged();
                // Notify every item so their Fill MultiBinding re-evaluates.
                foreach (var it in MapItems) it.NotifyFillChanged();
            }
        }

        /// <summary>True until the control has measured its viewport and
        /// fit-to-extents has run for the first time. Keeps subsequent
        /// size changes from stomping the user's pan/zoom.</summary>
        public bool NeedsInitialFit { get; set; } = true;

        public ZoneMapViewModel(NavigatorViewModel navigator)
        {
            _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));

            // Subscribe to upstream changes.
            _navigator.Zones.CollectionChanged += OnNavigatorZonesChanged;
            _navigator.PropertyChanged += OnNavigatorPropertyChanged;

            RebuildMapItems();
        }

        // -----------------------------------------------------------------
        // Event handlers - keep map in sync with the list
        // -----------------------------------------------------------------

        private void OnNavigatorZonesChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            // Zone list replaced (preset switch, refresh after save, etc.).
            // Full rebuild is simplest and fine at 1k items.
            RebuildMapItems();
            NeedsInitialFit = true;
            OnPropertyChanged(nameof(NeedsInitialFit));
        }

        private void OnNavigatorPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(NavigatorViewModel.SelectedLevelFilter):
                    RebuildMapItems();
                    NeedsInitialFit = true;
                    OnPropertyChanged(nameof(NeedsInitialFit));
                    break;

                case nameof(NavigatorViewModel.SelectedZoneRow):
                    SyncSelection();
                    break;

                case nameof(NavigatorViewModel.MaxClashCount):
                    // Heatmap normalisation factor changed - recolour.
                    foreach (var it in MapItems) it.NotifyFillChanged();
                    OnPropertyChanged(nameof(MaxClashCount));
                    break;
            }
        }

        /// <summary>Surfaces <c>NavigatorViewModel.MaxClashCount</c> for the fill binding's third input.</summary>
        public int MaxClashCount => _navigator.MaxClashCount;

        // -----------------------------------------------------------------
        // Items rebuild (respects the shared level filter)
        // -----------------------------------------------------------------

        private void RebuildMapItems()
        {
            MapItems.Clear();

            string levelFilter = _navigator.SelectedLevelFilter;
            bool filterActive = !string.IsNullOrEmpty(levelFilter)
                                && levelFilter != NavigatorViewModel.AllLevelsLabel;

            foreach (var row in _navigator.Zones)
            {
                if (filterActive
                    && !string.Equals(row.Level, levelFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var item = new ZoneMapItemViewModel(row);
                if (!item.IsRenderable) continue;
                MapItems.Add(item);
            }

            SyncSelection();
        }

        private void SyncSelection()
        {
            var sel = _navigator.SelectedZoneRow;
            foreach (var it in MapItems)
                it.IsSelected = sel != null && ReferenceEquals(it.Row, sel);
        }

        // -----------------------------------------------------------------
        // Click routing - single-click = select, double-click = open
        // -----------------------------------------------------------------

        public void HandleItemClick(ZoneMapItemViewModel item)
        {
            if (item == null) return;
            _navigator.SelectedZoneRow = item.Row;
        }

        public void HandleItemDoubleClick(ZoneMapItemViewModel item)
        {
            if (item == null) return;
            _navigator.SelectedZoneRow = item.Row;
            if (_navigator.OpenZoneCommand.CanExecute(item.Row))
                _navigator.OpenZoneCommand.Execute(item.Row);
        }

        // -----------------------------------------------------------------
        // Fit-to-extents bounds
        // -----------------------------------------------------------------

        /// <summary>
        /// Returns the axis-aligned world bounding rect of every
        /// currently-visible map item. Used to fit-to-extents on first
        /// render and whenever the user hits <c>F</c>.
        /// </summary>
        public System.Windows.Rect ComputeWorldBounds()
        {
            if (MapItems.Count == 0) return System.Windows.Rect.Empty;

            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity;
            double maxY = double.NegativeInfinity;

            foreach (var item in MapItems)
            {
                var row = item.Row.Model;
                if (row.Min == null || row.Max == null) continue;
                if (row.Min.X < minX) minX = row.Min.X;
                if (row.Min.Y < minY) minY = row.Min.Y;
                if (row.Max.X > maxX) maxX = row.Max.X;
                if (row.Max.Y > maxY) maxY = row.Max.Y;
            }

            if (double.IsInfinity(minX)) return System.Windows.Rect.Empty;
            return new System.Windows.Rect(minX, minY, maxX - minX, maxY - minY);
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
