using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using FountOfHopeStudyBiblePC.Helpers;
using FountOfHopeStudyBiblePC.ViewModels;
using MahApps.Metro.IconPacks;

namespace FountOfHopeStudyBiblePC.Controls
{
    public class BackgroundModal : UserControl
    {
        private readonly SemaphoreSlim _decodeSemaphore = new(3);
        private const int NoneIndex = 0;
        private const int MaxTextures = 33;
        private const int RandomIndex = 34;
        private const int FloatingOrbsIndex = 35;
        public const int CustomIndex = 36;

        private const double TileSize = 90;
        private const double TileSpacing = 12;

        private AppViewModel? _viewModel;
        private readonly Dictionary<int, Border> _tileBorders = new();

        private StackPanel? _tilesPanel;
        private TextBlock? _noneLabel;
        private PackIconMaterial? _customAddIcon;
        private Border? _card;
        private TextBlock? _titleText;
        private bool _built;

        /// <summary>
        /// Raised when the user taps the "Add Custom Image" button or the "+"
        /// tile. The host (MainWindow) handles the file dialog, copies the
        /// image into %AppData%, and updates the ViewModel.
        /// </summary>
        public event Action? PickCustomRequested;

        // XAML uses this ctor.
        public BackgroundModal()
        {
            Background = Brushes.Transparent;
            Visibility = Visibility.Collapsed;
        }

        // Callers that do `new BackgroundModal(vm)` still work.
        public BackgroundModal(AppViewModel viewModel) : this()
        {
            Bind(viewModel);
        }

        /// <summary>
        /// Attaches the modal to the ViewModel and starts tracking
        /// ShowBgModal / BgImageIndex / CustomTextureUri / DarkTheme.
        /// Does NOT build the UI — that happens the first time the modal is
        /// opened. Idempotent.
        /// </summary>
        public void Bind(AppViewModel viewModel)
        {
            if (ReferenceEquals(_viewModel, viewModel)) return;

            if (_viewModel is not null)
                _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

            _viewModel = viewModel;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;

            Visibility = _viewModel.ShowBgModal ? Visibility.Visible : Visibility.Collapsed;

            if (_viewModel.ShowBgModal)
            {
                EnsureBuilt();
                UpdateSelectionVisual();
                ScrollToSelected();
            }
        }

        private void EnsureBuilt()
        {
            if (_built || _viewModel is null) return;
            Build();
            _built = true;
        }

        private void OnViewModelPropertyChanged(object? sender,
            System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (_viewModel is null) return;

            switch (e.PropertyName)
            {
                case nameof(AppViewModel.ShowBgModal):
                    Dispatcher.Invoke(() =>
                    {
                        if (_viewModel.ShowBgModal)
                        {
                            EnsureBuilt();
                            UpdateSelectionVisual();
                            ScrollToSelected();
                        }
                        Visibility = _viewModel.ShowBgModal
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                    });
                    break;

                case nameof(AppViewModel.BgImageIndex):
                    Dispatcher.Invoke(() =>
                    {
                        UpdateSelectionVisual();
                        ScrollToSelected();
                    });
                    break;

                case nameof(AppViewModel.CustomTextureUri):
                    Dispatcher.Invoke(RebuildCustomTile);
                    break;

                case nameof(AppViewModel.DarkTheme):
                    Dispatcher.Invoke(() =>
                    {
                        RefreshCardBackground();
                        RebuildTiles();
                    });
                    break;

                case nameof(AppViewModel.DarkModalBackgroundColor):
                case nameof(AppViewModel.LightModalBackgroundColor):
                    Dispatcher.Invoke(RefreshCardBackground);
                    break;
            }
        }

        // ---------- layout ----------

        private void Build()
        {
            if (_viewModel is null) return;

            var root = new Grid();

            var backdrop = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
            };
            backdrop.MouseLeftButtonDown += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, backdrop))
                    Dismiss();
            };
            root.Children.Add(backdrop);

            _card = new Border
            {
                Background = new SolidColorBrush(_viewModel.DarkTheme
                    ? _viewModel.DarkModalBackgroundColor
                    : _viewModel.LightModalBackgroundColor),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(16),
                MaxWidth = 640,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect
                {
                    BlurRadius = 24,
                    ShadowDepth = 6,
                    Direction = 270,
                    Color = Colors.Black,
                    Opacity = 0.5,
                },
            };
            Grid.SetZIndex(_card, 1);
            root.Children.Add(_card);

            var content = new StackPanel();
            _card.Child = content;

            _titleText = new TextBlock
            {
                Text = "Select Background",
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = CardForeground(),
                Margin = new Thickness(0, 0, 0, 8),
            };
            content.Children.Add(_titleText);

            content.Children.Add(new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromArgb(0x33, 0x80, 0x80, 0x80)),
                Margin = new Thickness(0, 0, 0, 16),
            });

            _tilesPanel = new StackPanel { Orientation = Orientation.Horizontal };
            var scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                CanContentScroll = false,
                Content = _tilesPanel,
                Padding = new Thickness(0, 0, 0, 8),
            };

            scroll.PreviewMouseWheel += (_, e) =>
            {
                scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta);
                e.Handled = true;
            };

            bool clickInProgress = false;
            bool isDragging = false;
            Point dragStart = default;
            double dragStartOffset = 0;

            scroll.PreviewMouseLeftButtonDown += (_, e) =>
            {
                clickInProgress = true;
                dragStart = e.GetPosition(scroll);
                dragStartOffset = scroll.HorizontalOffset;
                isDragging = false;
            };

            scroll.PreviewMouseMove += (_, e) =>
            {
                if (!clickInProgress) return;
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    clickInProgress = false;
                    if (isDragging)
                    {
                        isDragging = false;
                        scroll.ReleaseMouseCapture();
                    }
                    return;
                }

                var dx = dragStart.X - e.GetPosition(scroll).X;
                if (!isDragging && Math.Abs(dx) > 8)
                {
                    isDragging = true;
                    scroll.CaptureMouse();
                }
                if (isDragging)
                    scroll.ScrollToHorizontalOffset(dragStartOffset + dx);
            };

            scroll.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (isDragging)
                {
                    isDragging = false;
                    scroll.ReleaseMouseCapture();
                    e.Handled = true;
                }
                clickInProgress = false;
            };

            content.Children.Add(scroll);

            BuildTiles();

            content.Children.Add(BuildActionButton(
                "Add Custom Image",
                PackIconMaterialKind.Plus,
                ThemeManager.PrimaryColor,
                Colors.White,
                PickCustomImage,
                new Thickness(0, 24, 0, 0)));

            if (!string.IsNullOrEmpty(_viewModel.CustomTextureUri))
            {
                content.Children.Add(BuildActionButton(
                    "Remove Custom Image",
                    null,
                    Colors.Transparent,
                    Colors.IndianRed,
                    RemoveCustomImage,
                    new Thickness(0, 8, 0, 0),
                    borderless: true));
            }

            var closeRow = new Grid { Margin = new Thickness(0, 16, 0, 0) };
            closeRow.ColumnDefinitions.Add(new ColumnDefinition
            { Width = new GridLength(1, GridUnitType.Star) });
            closeRow.ColumnDefinitions.Add(new ColumnDefinition
            { Width = GridLength.Auto });

            var closeBtn = new Button
            {
                Content = new TextBlock
                {
                    Text = "Close",
                    Foreground = Brushes.White,
                    FontWeight = FontWeights.SemiBold,
                },
                Padding = new Thickness(20, 8, 20, 8),
                Background = new SolidColorBrush(ThemeManager.PrimaryColor),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
            };
            closeBtn.Click += (_, __) => Dismiss();
            Grid.SetColumn(closeBtn, 1);
            closeRow.Children.Add(closeBtn);
            content.Children.Add(closeRow);

            Content = root;
        }

        private void RefreshCardBackground()
        {
            if (_card is null || _viewModel is null) return;

            _card.Background = new SolidColorBrush(_viewModel.DarkTheme
                ? _viewModel.DarkModalBackgroundColor
                : _viewModel.LightModalBackgroundColor);

            if (_titleText is not null)
                _titleText.Foreground = CardForeground();
        }

        // ---------- tiles ----------

        private void RebuildTiles()
        {
            if (_viewModel is null) return;
            _tileBorders.Clear();
            if (_tilesPanel is null) return;
            _tilesPanel.Children.Clear();
            BuildTiles();
            UpdateSelectionVisual();
            ScrollToSelected();
        }

        private void RebuildCustomTile()
        {
            if (_tilesPanel is null || _viewModel is null) return;

            if (_tileBorders.TryGetValue(CustomIndex, out var oldTile))
            {
                var idx = _tilesPanel.Children.IndexOf(oldTile);
                if (idx >= 0)
                {
                    _tilesPanel.Children.RemoveAt(idx);
                    _tileBorders.Remove(CustomIndex);
                    var newTile = BuildCustomTile();
                    _tilesPanel.Children.Insert(idx, newTile);
                }
            }
            UpdateSelectionVisual();
        }

        private void BuildTiles()
        {
            if (_tilesPanel is null || _viewModel is null) return;

            _tilesPanel.Children.Add(BuildTile(NoneIndex, BuildNoneContent()));

            // 33 texture tiles always present so indices 34/35/36 match Kotlin.
            // Extra slots (when fewer than 33 files exist) render empty.
            for (int i = 1; i <= MaxTextures; i++)
            {
                var filename = i <= _viewModel.Textures.Count
                    ? _viewModel.Textures[i - 1]
                    : null;

                if (filename is null)
                {
                    _tilesPanel.Children.Add(BuildTile(i, BuildEmptyTextureContent()));
                    continue;
                }

                var placeholder = BuildTexturePlaceholder();
                var tile = BuildTile(i, placeholder);
                _tilesPanel.Children.Add(tile);
                LoadTextureAsync(filename, tile, i);
            }

            _tilesPanel.Children.Add(BuildTile(RandomIndex, BuildRandomContent()));
            _tilesPanel.Children.Add(BuildTile(FloatingOrbsIndex, BuildFloatingOrbsContent()));
            _tilesPanel.Children.Add(BuildCustomTile());

            UpdateSelectionVisual();
        }

        private Border BuildTile(int index, FrameworkElement content, Action? onClick = null)
        {
            var border = new Border
            {
                Width = TileSize,
                Height = TileSize,
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, TileSpacing, 0),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Background = new SolidColorBrush(Color.FromArgb(0x22, 0x80, 0x80, 0x80)),
                ClipToBounds = true,
                Cursor = Cursors.Hand,
                Child = content,
            };
            border.MouseLeftButtonUp += (_, __) =>
            {
                if (onClick is not null) onClick();
                else SelectIndex(index);
            };
            _tileBorders[index] = border;
            return border;
        }

        private Border BuildCustomTile()
        {
            var customUri = _viewModel?.CustomTextureUri;
            if (!string.IsNullOrEmpty(customUri))
            {
                var placeholder = BuildTexturePlaceholder();
                var tile = BuildTile(CustomIndex, placeholder);
                LoadCustomImageAsync(customUri, tile);
                return tile;
            }

            var add = new PackIconMaterial
            {
                Kind = PackIconMaterialKind.Plus,
                Width = 25,
                Height = 25,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0x80, 0x80, 0x80)),
            };
            _customAddIcon = add;
            return BuildTile(CustomIndex, add, PickCustomImage);
        }

        private FrameworkElement BuildNoneContent()
        {
            _noneLabel = new TextBlock
            {
                Text = "None",
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0x80, 0x80, 0x80)),
            };
            return _noneLabel;
        }

        private FrameworkElement BuildTexturePlaceholder()
        {
            var grid = new Grid
            {
                Background = new SolidColorBrush(Color.FromArgb(0x22, 0x80, 0x80, 0x80)),
            };
            grid.Children.Add(new PackIconMaterial
            {
                Kind = PackIconMaterialKind.ImageOutline,
                Width = 30,
                Height = 30,
                Foreground = new SolidColorBrush(Color.FromArgb(0x66, 0x80, 0x80, 0x80)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
            return grid;
        }

        private FrameworkElement BuildEmptyTextureContent() => new Grid
        {
            Background = new SolidColorBrush(Color.FromArgb(0x11, 0x80, 0x80, 0x80)),
        };

        private FrameworkElement BuildRandomContent()
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
            };
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0x6B, 0x6B), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x4E, 0xC5, 0xCA), 0.5));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x7B, 0x68, 0xEE), 1.0));
            return new Border { Background = brush };
        }

        private FrameworkElement BuildFloatingOrbsContent()
        {
            var canvas = new Grid
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x2E)),
            };
            canvas.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = TileSize * 0.8,
                Height = TileSize * 0.8,
                Fill = new RadialGradientBrush(
                    Color.FromArgb(0xCC, 0x60, 0xB0, 0xFF),
                    Color.FromArgb(0x00, 0x60, 0xB0, 0xFF)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-15, -15, 0, 0),
            });
            canvas.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = TileSize * 0.6,
                Height = TileSize * 0.6,
                Fill = new RadialGradientBrush(
                    Color.FromArgb(0xCC, 0xFF, 0x80, 0xC0),
                    Color.FromArgb(0x00, 0xFF, 0x80, 0xC0)),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -10, -10),
            });
            return canvas;
        }

        private void LoadTextureAsync(string filename, Border tile, int index)
        {
            _ = Task.Run(async () =>
            {
                await _decodeSemaphore.WaitAsync();
                try
                {
                    var source = LoadTexture(filename);
                    if (source is null) return;

                    if (Dispatcher.HasShutdownStarted) return;
                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        // Guard: if RebuildTiles replaced the tile meanwhile, skip.
                        if (!_tileBorders.TryGetValue(index, out var current) ||
                            !ReferenceEquals(current, tile))
                            return;

                        if (tile.Child is Grid g)
                        {
                            g.Children.Clear();
                            g.Children.Add(new Image
                            {
                                Source = source,
                                Stretch = Stretch.UniformToFill,
                            });
                        }
                    }), System.Windows.Threading.DispatcherPriority.Background);
                }
                finally
                {
                    _decodeSemaphore.Release();
                }
            });
        }

        private void LoadCustomImageAsync(string customUri, Border tile)
        {
            _ = Task.Run(async () =>
            {
                await _decodeSemaphore.WaitAsync();
                try
                {
                    var source = LoadImageFromPath(customUri,
                        decodePixelWidth: (int)(TileSize * 2));
                    if (source is null) return;

                    if (Dispatcher.HasShutdownStarted) return;
                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!_tileBorders.TryGetValue(CustomIndex, out var current) ||
                            !ReferenceEquals(current, tile))
                            return;

                        if (tile.Child is Grid g)
                        {
                            g.Children.Clear();
                            g.Children.Add(new Image
                            {
                                Source = source,
                                Stretch = Stretch.UniformToFill,
                            });
                        }
                    }), System.Windows.Threading.DispatcherPriority.Background);
                }
                finally
                {
                    _decodeSemaphore.Release();
                }
            });
        }

        private void SelectIndex(int index)
        {
            if (_viewModel is null) return;
            _viewModel.BgImageIndex = index;
            UpdateSelectionVisual();
        }

        private void UpdateSelectionVisual()
        {
            if (_viewModel is null) return;

            var primary = new SolidColorBrush(ThemeManager.PrimaryColor);
            var muted = new SolidColorBrush(Color.FromArgb(0x99, 0x80, 0x80, 0x80));

            foreach (var (index, border) in _tileBorders)
                border.BorderBrush = index == _viewModel.BgImageIndex
                    ? primary
                    : Brushes.Transparent;

            if (_noneLabel is not null)
                _noneLabel.Foreground = _viewModel.BgImageIndex == NoneIndex ? primary : muted;
            if (_customAddIcon is not null)
                _customAddIcon.Foreground = _viewModel.BgImageIndex == CustomIndex ? primary : muted;
        }

        private void PickCustomImage()
        {
            PickCustomRequested?.Invoke();
        }

        private void RemoveCustomImage()
        {
            if (_viewModel is null) return;

            if (_viewModel.BgImageIndex == CustomIndex)
                _viewModel.BgImageIndex = NoneIndex;
            _viewModel.CustomTextureUri = null;
        }

        private void Dismiss()
        {
            if (_viewModel is not null) _viewModel.ShowBgModal = false;
        }

        private void ScrollToSelected()
        {
            if (_viewModel is null) return;
            if (_tileBorders.TryGetValue(_viewModel.BgImageIndex, out var border))
                border.BringIntoView();
        }

        private Brush CardForeground() => new SolidColorBrush(
            (_viewModel?.DarkTheme ?? false) ? Colors.White : Colors.Black);

        private Button BuildActionButton(
            string label,
            PackIconMaterialKind? icon,
            Color bgColor,
            Color fgColor,
            Action onClick,
            Thickness margin,
            bool borderless = false)
        {
            var stack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            if (icon.HasValue)
            {
                stack.Children.Add(new PackIconMaterial
                {
                    Kind = icon.Value,
                    Width = 20,
                    Height = 20,
                    Foreground = new SolidColorBrush(fgColor),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0),
                });
            }
            stack.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(fgColor),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var btn = new Button
            {
                Content = stack,
                Height = 40,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Background = borderless ? Brushes.Transparent : new SolidColorBrush(bgColor),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                Margin = margin,
            };
            btn.Click += (_, __) => onClick();
            return btn;
        }


        private BitmapImage? LoadTexture(string filename)
        {
            var full = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "Assets", "textures", filename);
            return LoadImageFromPath(full, decodePixelWidth: (int)(TileSize * 2));
        }

        private static BitmapImage? LoadImageFromPath(string path, int decodePixelWidth = 0)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                if (decodePixelWidth > 0)
                    bmp.DecodePixelWidth = decodePixelWidth;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }
    }
}