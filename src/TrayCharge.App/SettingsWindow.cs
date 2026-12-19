using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;
using TrayCharge.Core.Tray;

namespace TrayCharge.App;

public sealed class SettingsWindow : Window
{
    private static readonly DataFormat<string> DeviceIdDataFormat = DataFormat.CreateStringApplicationFormat("traycharge-device-id");

    private readonly AppController _controller;
    private readonly IconRenderer _renderer = new();
    private readonly Action _restartApp;

    private string _activeTab = "devices";
    private string? _selectedDeviceId;
    private string? _selectedGroupId;

    private readonly StackPanel _darkPreviewStrip = new() { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _lightPreviewStrip = new() { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _mainContent = new();
    private readonly StackPanel _inspectorPanel = new() { Spacing = 10 };
    private readonly Dictionary<string, Button> _tabButtons = new();
    private readonly Button _undoBtn;
    private readonly Button _revertBtn;

    private bool _allowClose;

    public SettingsWindow(AppController controller, Action restartApp)
    {
        _controller = controller;
        _restartApp = restartApp;

        Title = "TrayCharge — Settings";
        Width = 1120;
        Height = 720;
        MinWidth = 900;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _undoBtn = new Button { Content = "Undo", Classes = { "blocky" }, IsEnabled = false };
        _undoBtn.Click += (_, _) => { _controller.Undo(); RefreshAll(); };

        _revertBtn = new Button { Content = "Revert", Classes = { "blocky" } };
        _revertBtn.Click += (_, _) => { _controller.RevertToSessionStart(); RefreshAll(); };

        Closing += (_, e) =>
        {
            if (!_allowClose)
            {
                e.Cancel = true;
                Hide();
            }
        };

        BuildShell();
        MaterialHelper.Apply(this, _controller.Config.Appearance);

        _controller.DevicesUpdated += _ => Dispatcher.UIThread.Post(() =>
        {
            RefreshPreviewBanner();
            if (_activeTab is "devices" or "groups")
                RefreshMainContent();
        });
        _controller.ConfigChanged += () => Dispatcher.UIThread.Post(() =>
        {
            MaterialHelper.Apply(this, _controller.Config.Appearance);
            _undoBtn.IsEnabled = _controller.CanUndo;
            RefreshPreviewBanner();
        });

        Opened += (_, _) => RefreshAll();
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    private void BuildShell()
    {
        var root = new DockPanel();

        // Safe Mode banner
        if (_controller.IsSafeMode)
        {
            var recoverBtn = new Button
            {
                Content = "Recover & Restart",
                Background = new SolidColorBrush(Color.Parse("#FFFFFF")),
                Foreground = new SolidColorBrush(Color.Parse("#7F1D1D")),
                FontWeight = FontWeight.Bold,
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(10, 4)
            };
            recoverBtn.Click += (_, _) =>
            {
                _controller.Guard.Recover();
                _restartApp();
            };

            var banner = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#991B1B")),
                BorderBrush = new SolidColorBrush(Color.Parse("#EF4444")),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(14, 8),
                Child = new DockPanel
                {
                    Children =
                    {
                        recoverBtn,
                        new TextBlock
                        {
                            Text = "SAFE MODE — custom icons and transparency effects disabled due to repeated crashes.",
                            Foreground = Brushes.White,
                            FontWeight = FontWeight.SemiBold,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    }
                }
            };
            DockPanel.SetDock(recoverBtn, Dock.Right);
            DockPanel.SetDock(banner, Dock.Top);
            root.Children.Add(banner);
        }

        // Top preview banner (dark & light taskbar strips)
        var topBanner = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#AA161920")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2A2F3A")),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 10),
            Child = new DockPanel
            {
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 6,
                        VerticalAlignment = VerticalAlignment.Center,
                        [DockPanel.DockProperty] = Dock.Right,
                        Children = { _undoBtn, _revertBtn }
                    },
                    new StackPanel
                    {
                        Spacing = 6,
                        Children =
                        {
                            new TextBlock { Text = "LIVE TRAY PREVIEW (16 / 24 / 32 PX)", Classes = { "section-header" } },
                            new StackPanel
                            {
                                Orientation = Orientation.Horizontal,
                                Spacing = 12,
                                Children =
                                {
                                    new Border
                                    {
                                        Background = new SolidColorBrush(Color.Parse("#1C1C1C")),
                                        BorderBrush = new SolidColorBrush(Color.Parse("#323846")),
                                        BorderThickness = new Thickness(1),
                                        CornerRadius = new CornerRadius(2),
                                        Padding = new Thickness(10, 6),
                                        Child = _darkPreviewStrip
                                    },
                                    new Border
                                    {
                                        Background = new SolidColorBrush(Color.Parse("#F3F3F3")),
                                        BorderBrush = new SolidColorBrush(Color.Parse("#CBD5E1")),
                                        BorderThickness = new Thickness(1),
                                        CornerRadius = new CornerRadius(2),
                                        Padding = new Thickness(10, 6),
                                        Child = _lightPreviewStrip
                                    }
                                }
                            }
                        }
                    }
                }
            }
        };
        DockPanel.SetDock(topBanner, Dock.Top);
        root.Children.Add(topBanner);

        // Left navigation sidebar
        var sidebar = new Border
        {
            Width = 200,
            Background = new SolidColorBrush(Color.Parse("#AA15181F")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2A2F3A")),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(8, 12),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = "TRAYCHARGE", FontSize = 14, FontWeight = FontWeight.Bold, LetterSpacing = 1.5, Margin = new Thickness(10, 0, 0, 10) },
                    MakeNavButton("devices", "Devices"),
                    MakeNavButton("groups", "Tray Layout & Groups"),
                    MakeNavButton("appearance", "Appearance & Effects"),
                    MakeNavButton("alerts", "Alerts & Safety"),
                    MakeNavButton("general", "General & Diagnostics")
                }
            }
        };
        DockPanel.SetDock(sidebar, Dock.Left);
        root.Children.Add(sidebar);

        // Right docked live inspector panel
        var inspector = new Border
        {
            Width = 290,
            Background = new SolidColorBrush(Color.Parse("#BB15181F")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2A2F3A")),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = new ScrollViewer
            {
                Padding = new Thickness(12),
                Content = new StackPanel
                {
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock { Text = "LIVE INSPECTOR", Classes = { "section-header" } },
                        _inspectorPanel
                    }
                }
            }
        };
        DockPanel.SetDock(inspector, Dock.Right);
        root.Children.Add(inspector);

        // Center content area
        root.Children.Add(new ScrollViewer
        {
            Padding = new Thickness(16),
            Content = _mainContent
        });

        Content = root;
        UpdateTabHighlight();
    }

    private Button MakeNavButton(string id, string label)
    {
        var btn = new Button { Content = label, Classes = { "nav-tab" } };
        btn.Click += (_, _) =>
        {
            _activeTab = id;
            UpdateTabHighlight();
            RefreshMainContent();
            RefreshInspector();
        };
        _tabButtons[id] = btn;
        return btn;
    }

    private void UpdateTabHighlight()
    {
        foreach (var (id, btn) in _tabButtons)
        {
            if (id == _activeTab) btn.Classes.Add("active");
            else btn.Classes.Remove("active");
        }
    }

    private void RefreshAll()
    {
        _undoBtn.IsEnabled = _controller.CanUndo;
        RefreshPreviewBanner();
        RefreshMainContent();
        RefreshInspector();
    }

    private void RefreshPreviewBanner()
    {
        _darkPreviewStrip.Children.Clear();
        _lightPreviewStrip.Children.Clear();

        var devices = _controller.GetVisibleDevices();
        var groups = _controller.GetEffectiveGroups(devices);
        var map = devices.ToDictionary(d => d.Id, StringComparer.Ordinal);

        if (groups.Count == 0)
        {
            var msg = new TextBlock { Text = "No icons", FontSize = 11, Foreground = Brushes.Gray };
            _darkPreviewStrip.Children.Add(msg);
            return;
        }

        foreach (var grp in groups.Take(6))
        {
            var devs = grp.DeviceIds.Where(map.ContainsKey).Select(id => map[id]).ToList();
            _darkPreviewStrip.Children.Add(MakePreviewGroup(grp, devs, dark: true));
            _lightPreviewStrip.Children.Add(MakePreviewGroup(grp, devs, dark: false));
        }
    }

    private readonly Dictionary<Button, string> _themeChipThemes = new();

    private Control MakeThemeChip(UserTheme t)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var swatches = t.StateColors.UseLevelRamp
            ? new[] { t.StateColors.RampRed, t.StateColors.RampOrange, t.StateColors.RampYellow, t.StateColors.RampLime, t.StateColors.RampGreen }
            : new[] { t.StateColors.Critical, t.StateColors.Low, t.StateColors.Full, t.StateColors.Charging };
        foreach (var hex in swatches)
        {
            IBrush bg;
            try { bg = new SolidColorBrush(Color.Parse(hex)); }
            catch { bg = Brushes.Gray; }
            sp.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Background = bg });
        }
        sp.Children.Add(new TextBlock { Text = t.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });

        var btn = new Button
        {
            Content = sp,
            Classes = { _controller.Config.Appearance.ThemeId == t.Id ? "accent" : "blocky" },
            Margin = new Thickness(0, 0, 8, 8)
        };
        btn.Click += (_, _) =>
        {
            _controller.PushUndoSnapshot();
            ThemeLibrary.Apply(_controller.Config, t);
            _controller.ApplyConfigLive();
            RefreshAll();
        };
        _themeChipThemes[btn] = t.Id;
        return btn;
    }

    /// <summary>Called when the user hand-edits colors/material: the active theme becomes "Custom (edited)".</summary>
    private void DetachIfThemed()
    {
        var a = _controller.Config.Appearance;
        if (a.ThemeId is null) return;
        a.ThemeId = null;
        a.PresetName = "Custom (edited)";
        foreach (var btn in _themeChipThemes.Keys)
            btn.Classes.Remove("accent");
    }

    private Control MakePreviewGroup(TrayGroup grp, List<Device> devs, bool dark)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var size in new[] { 16, 24, 32 })
        {
            var png = _renderer.RenderPng(grp, devs, _controller.Config.Appearance, size, darkTaskbar: dark, showPercent: grp.ShowPercent);
            using var ms = new MemoryStream(png);
            stack.Children.Add(new Image { Source = new Bitmap(ms), Width = size, Height = size });
        }
        ToolTip.SetTip(stack, grp.Name);
        return stack;
    }

    private void RefreshMainContent()
    {
        _mainContent.Content = _activeTab switch
        {
            "devices" => BuildDevicesTab(),
            "groups" => BuildGroupsTab(),
            "appearance" => BuildAppearanceTab(),
            "alerts" => BuildAlertsTab(),
            "general" => BuildGeneralTab(),
            _ => BuildDevicesTab()
        };
    }

    // ---------- TAB 1: DEVICES ----------
    private Control BuildDevicesTab()
    {
        var devices = _controller.GetVisibleDevices();
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new DockPanel
        {
            Children =
            {
                MakeButton("Force Refresh", "blocky", () => _controller.DeviceManager.ForceRefresh(), Dock.Right),
                new TextBlock { Text = $"CONNECTED & CACHED DEVICES ({devices.Count})", Classes = { "section-header" }, VerticalAlignment = VerticalAlignment.Center }
            }
        });

        if (devices.Count == 0)
        {
            panel.Children.Add(new Border
            {
                Classes = { "card" },
                Child = new TextBlock
                {
                    Text = "No battery devices detected yet. Connect a Bluetooth/Xbox device or enable Demo Devices in General & Diagnostics.",
                    Foreground = new SolidColorBrush(Color.Parse("#9CA3AF")),
                    TextWrapping = TextWrapping.Wrap
                }
            });
            return panel;
        }

        var grid = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var d in devices)
        {
            var isSelected = _selectedDeviceId == d.Id;
            var skCol = IconRenderer.ResolveStateColor(d, _controller.Config.Appearance);
            var avCol = Color.FromArgb(skCol.Alpha, skCol.Red, skCol.Green, skCol.Blue);
            var hidden = _controller.Config.Devices.TryGetValue(d.Id, out var ds) && ds.Hidden;

            var tile = new Border
            {
                Width = 220,
                Margin = new Thickness(0, 0, 10, 10),
                Classes = { isSelected ? "card-selected" : "card" },
                Opacity = d.IsConnected ? (hidden ? 0.55 : 1.0) : 0.45,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new StackPanel
                {
                    Spacing = 6,
                    Children =
                    {
                        new DockPanel
                        {
                            Children =
                            {
                                new TextBlock
                                {
                                    Text = d.IsConnected ? (d.BatteryPct.HasValue ? $"{d.BatteryPct}%" : "?") : "OFFLINE",
                                    FontSize = 14,
                                    FontWeight = FontWeight.Bold,
                                    Foreground = new SolidColorBrush(avCol),
                                    [DockPanel.DockProperty] = Dock.Right
                                },
                                new TextBlock
                                {
                                    Text = d.DisplayName,
                                    FontSize = 12,
                                    FontWeight = FontWeight.SemiBold,
                                    TextTrimming = TextTrimming.CharacterEllipsis
                                }
                            }
                        },
                        new ProgressBar
                        {
                            Minimum = 0, Maximum = 100,
                            Value = d.IsConnected ? (d.BatteryPct ?? 0) : 0,
                            Height = 7, CornerRadius = new CornerRadius(1),
                            Foreground = new SolidColorBrush(avCol),
                            Background = new SolidColorBrush(Color.Parse("#2A2F3A"))
                        },
                        new TextBlock
                        {
                            Text = $"{d.Category} · {d.ConnectionLabel}" + (d.ChargingState == ChargingState.Charging ? " · ⚡" : ""),
                            FontSize = 10,
                            Foreground = new SolidColorBrush(Color.Parse("#9CA3AF"))
                        },
                        new TextBlock
                        {
                            Text = d.IsConnected ? $"Source: {d.Source}" : $"Last seen {d.LastSeen:HH:mm:ss}",
                            FontSize = 10,
                            Foreground = new SolidColorBrush(Color.Parse("#6B7280"))
                        }
                    }
                }
            };

            tile.PointerPressed += (_, _) =>
            {
                _selectedDeviceId = d.Id;
                _selectedGroupId = null;
                RefreshMainContent();
                RefreshInspector();
            };

            grid.Children.Add(tile);
        }

        panel.Children.Add(grid);
        return panel;
    }

    // ---------- TAB 2: TRAY LAYOUT & GROUPS ----------
    private Control BuildGroupsTab()
    {
        var devices = _controller.GetVisibleDevices();
        var map = devices.ToDictionary(d => d.Id, StringComparer.Ordinal);
        var panel = new StackPanel { Spacing = 14 };

        var newBtn = new Button { Content = "+ New Group", Classes = { "accent" } };
        newBtn.Click += (_, _) =>
        {
            _controller.PushUndoSnapshot();
            var grp = new TrayGroup { Name = $"Group {_controller.Config.Groups.Count + 1}", Layout = GroupLayout.SideBySide };
            if (devices.Count > 0) grp.DeviceIds.Add(devices[0].Id);
            _controller.Config.Groups.Add(grp);
            _selectedGroupId = grp.Id;
            _selectedDeviceId = null;
            _controller.ApplyConfigLive();
            RefreshAll();
        };

        panel.Children.Add(new DockPanel
        {
            Children =
            {
                newBtn,
                new TextBlock { Text = "DRAG DEVICES INTO A GROUP SLOT (OR USE +)", Classes = { "section-header" }, VerticalAlignment = VerticalAlignment.Center }
            }
        });
        DockPanel.SetDock(newBtn, Dock.Right);

        // Device pool (draggable chips)
        var pool = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var d in devices)
        {
            var chip = new Border
            {
                Background = new SolidColorBrush(Color.Parse("#222734")),
                BorderBrush = new SolidColorBrush(Color.Parse("#3DA5FF")),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(8, 4),
                Margin = new Thickness(0, 0, 6, 6),
                Cursor = new Cursor(StandardCursorType.SizeAll),
                Child = new TextBlock { Text = $"{d.DisplayName} ({d.BatteryPct?.ToString() ?? "?"}%)", FontSize = 11 }
            };

            chip.PointerPressed += async (_, e) =>
            {
                if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed) return;
                var data = new DataTransfer();
                data.Add(DataTransferItem.Create(DeviceIdDataFormat, d.Id));
                await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Copy);
            };
            pool.Children.Add(chip);
        }

        panel.Children.Add(new Border
        {
            Classes = { "card" },
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "DEVICE POOL", Classes = { "section-header" } },
                    pool
                }
            }
        });

        // Group cards
        if (_controller.Config.Groups.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "No custom groups defined — TrayCharge is showing one automatic icon per connected device. Click '+ New Group' to combine multiple devices into one icon.",
                Foreground = new SolidColorBrush(Color.Parse("#9CA3AF")),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
        }

        for (var i = 0; i < _controller.Config.Groups.Count; i++)
        {
            var grp = _controller.Config.Groups[i];
            var idx = i;
            var groupDevs = grp.DeviceIds.Where(map.ContainsKey).Select(id => map[id]).ToList();
            var png = _renderer.RenderPng(grp, groupDevs, _controller.Config.Appearance, 32, darkTaskbar: true, showPercent: grp.ShowPercent);
            using var ms = new MemoryStream(png);

            var memberList = new StackPanel { Spacing = 4 };
            foreach (var did in grp.DeviceIds.ToList())
            {
                var label = map.TryGetValue(did, out var dev) ? dev.DisplayName : did;
                var rem = new Button { Content = "✕", Classes = { "blocky" }, Padding = new Thickness(6, 2), FontSize = 10 };
                rem.Click += (_, _) =>
                {
                    _controller.PushUndoSnapshot();
                    grp.DeviceIds.Remove(did);
                    _controller.ApplyConfigLive();
                    RefreshAll();
                };
                memberList.Children.Add(new DockPanel
                {
                    Children =
                    {
                        rem,
                        new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center }
                    }
                });
                DockPanel.SetDock(rem, Dock.Right);
            }

            // "+" fallback button to add any device without dragging
            var addCombo = new ComboBox
            {
                PlaceholderText = "+ Add device…",
                ItemsSource = devices.Select(d => d.DisplayName).ToList(),
                FontSize = 11,
                Width = 170
            };
            addCombo.SelectionChanged += (_, _) =>
            {
                if (addCombo.SelectedIndex < 0) return;
                var target = devices[addCombo.SelectedIndex];
                if (!grp.DeviceIds.Contains(target.Id))
                {
                    _controller.PushUndoSnapshot();
                    grp.DeviceIds.Add(target.Id);
                    _controller.ApplyConfigLive();
                    RefreshAll();
                }
            };

            var upBtn = MakeSmallBtn("↑", () => MoveGroup(idx, -1));
            var downBtn = MakeSmallBtn("↓", () => MoveGroup(idx, 1));
            var delBtn = MakeSmallBtn("Delete", () =>
            {
                _controller.PushUndoSnapshot();
                _controller.Config.Groups.Remove(grp);
                if (_selectedGroupId == grp.Id) _selectedGroupId = null;
                _controller.ApplyConfigLive();
                RefreshAll();
            });

            var card = new Border
            {
                Classes = { _selectedGroupId == grp.Id ? "card-selected" : "card" },
                Child = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new DockPanel
                        {
                            Children =
                            {
                                new StackPanel
                                {
                                    Orientation = Orientation.Horizontal,
                                    Spacing = 4,
                                    [DockPanel.DockProperty] = Dock.Right,
                                    Children = { upBtn, downBtn, delBtn }
                                },
                                new StackPanel
                                {
                                    Orientation = Orientation.Horizontal,
                                    Spacing = 10,
                                    Children =
                                    {
                                        new Image { Source = new Bitmap(ms), Width = 32, Height = 32 },
                                        new StackPanel
                                        {
                                            Children =
                                            {
                                                new TextBlock { Text = grp.Name, FontWeight = FontWeight.Bold, FontSize = 13 },
                                                new TextBlock { Text = $"{grp.Layout} · {grp.Style}", FontSize = 11, Foreground = new SolidColorBrush(Color.Parse("#9CA3AF")) }
                                            }
                                        }
                                    }
                                }
                            }
                        },
                        memberList,
                        addCombo
                    }
                }
            };

            DragDrop.SetAllowDrop(card, true);
            card.AddHandler(DragDrop.DropEvent, (_, e) =>
            {
                if (e.DataTransfer.TryGetValue(DeviceIdDataFormat) is string did && !grp.DeviceIds.Contains(did))
                {
                    _controller.PushUndoSnapshot();
                    grp.DeviceIds.Add(did);
                    _controller.ApplyConfigLive();
                    RefreshAll();
                }
            });
            card.PointerPressed += (_, _) =>
            {
                _selectedGroupId = grp.Id;
                _selectedDeviceId = null;
                RefreshMainContent();
                RefreshInspector();
            };

            panel.Children.Add(card);
        }

        return panel;
    }

    private void MoveGroup(int index, int delta)
    {
        var target = index + delta;
        var list = _controller.Config.Groups;
        if (target < 0 || target >= list.Count) return;
        _controller.PushUndoSnapshot();
        (list[index], list[target]) = (list[target], list[index]);
        _controller.ApplyConfigLive();
        RefreshAll();
    }

    // ---------- TAB 3: APPEARANCE & EFFECTS ----------
    private Control BuildAppearanceTab()
    {
        var a = _controller.Config.Appearance;
        var panel = new StackPanel { Spacing = 14 };

        panel.Children.Add(new TextBlock { Text = "THEMES", Classes = { "section-header" } });
        var themeWrap = new WrapPanel();
        foreach (var theme in ThemeLibrary.BuiltIns.Concat(ThemeLibrary.LoadCustom(_controller.Paths.ThemesDir)))
            themeWrap.Children.Add(MakeThemeChip(theme));
        if (a.ThemeId is null)
        {
            themeWrap.Children.Add(new Button
            {
                Content = "Custom (edited)",
                Classes = { "accent" },
                Margin = new Thickness(0, 0, 8, 8),
                IsEnabled = false
            });
        }
        var manageBtn = new Button { Content = "Manage Themes\u2026", Classes = { "blocky" }, Margin = new Thickness(0, 0, 8, 8) };
        manageBtn.Click += (_, _) =>
        {
            var win = new ThemeManagerWindow(_controller, RefreshAll);
            win.Show();
        };
        themeWrap.Children.Add(manageBtn);
        panel.Children.Add(themeWrap);

        var fontChoices = new[] { a.FontFamily, "Inter", "Segoe UI", "Arial", "Roboto", "Noto Sans", "Consolas" }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var fontCombo = new ComboBox { ItemsSource = fontChoices, SelectedItem = a.FontFamily, Width = 180 };
        fontCombo.SelectionChanged += (_, _) =>
        {
            if (fontCombo.SelectedItem is string family && family != a.FontFamily)
            {
                _controller.PushUndoSnapshot();
                a.FontFamily = family;
                _controller.ApplyConfigLive();
            }
        };
        var fontWeight = MakeSlider(100, 900, a.FontWeight, 100, v =>
        {
            a.FontWeight = (int)v;
            _controller.ApplyConfigLive();
        });
        var fontSize = MakeSlider(5, 24, a.FontSize, 1, v =>
        {
            a.FontSize = v;
            _controller.ApplyConfigLive();
        });
        var fontOutline = MakeSlider(0, 3, a.FontOutlineWidth, 0.25, v =>
        {
            a.FontOutlineWidth = v;
            _controller.ApplyConfigLive();
        });
        panel.Children.Add(MakeCard("ICON TYPOGRAPHY",
            MakeRow("Font Family", fontCombo),
            MakeRow($"Font Weight ({a.FontWeight})", fontWeight),
            MakeRow($"Font Size ({a.FontSize:0.0}px)", fontSize),
            MakeRow($"Text Outline ({a.FontOutlineWidth:0.00}px)", fontOutline),
            MakeToggle("Pixel-snap small numeric icons", a.PixelSnap, v => { a.PixelSnap = v; _controller.ApplyConfigLive(); })));

        var colors = a.StateColors;
        var stateOpacity = MakeSlider(0.1, 1.0, a.StateOpacity, 0.05, v =>
        {
            a.StateOpacity = v;
            _controller.ApplyConfigLive();
        });
        panel.Children.Add(MakeCard("BATTERY STATE APPEARANCE", new Control[]
        {
            MakeColorRow("Full", colors.Full, value => { DetachIfThemed(); colors.Full = value; }),
            MakeColorRow("Normal", colors.Normal, value => { DetachIfThemed(); colors.Normal = value; }),
            MakeColorRow("Low", colors.Low, value => { DetachIfThemed(); colors.Low = value; }),
            MakeColorRow("Critical", colors.Critical, value => { DetachIfThemed(); colors.Critical = value; }),
            MakeColorRow("Charging", colors.Charging, value => { DetachIfThemed(); colors.Charging = value; }),
            MakeColorRow("Disconnected", colors.Disconnected, value => { DetachIfThemed(); colors.Disconnected = value; }),
            MakeColorRow("Unknown", colors.Unknown, value => { DetachIfThemed(); colors.Unknown = value; }),
            MakeToggle("Continuous level ramp (red→orange→yellow→lime→green)", colors.UseLevelRamp, v => { DetachIfThemed(); colors.UseLevelRamp = v; _controller.ApplyConfigLive(); }),
            MakeColorRow("Ramp 0%", colors.RampRed, value => { DetachIfThemed(); colors.RampRed = value; }),
            MakeColorRow("Ramp 25%", colors.RampOrange, value => { DetachIfThemed(); colors.RampOrange = value; }),
            MakeColorRow("Ramp 50%", colors.RampYellow, value => { DetachIfThemed(); colors.RampYellow = value; }),
            MakeColorRow("Ramp 75%", colors.RampLime, value => { DetachIfThemed(); colors.RampLime = value; }),
            MakeColorRow("Ramp 100%", colors.RampGreen, value => { DetachIfThemed(); colors.RampGreen = value; }),
            MakeRow($"Icon State Opacity ({a.StateOpacity:0.00})", stateOpacity),
            MakeToggle("Animate charging pulse", a.AnimateCharging, v => { a.AnimateCharging = v; _controller.ApplyConfigLive(); })
        }));

        // Material & Tint card
        var matCombo = new ComboBox { ItemsSource = Enum.GetValues<WindowMaterial>(), SelectedItem = a.Material, Width = 180 };
        matCombo.SelectionChanged += (_, _) =>
        {
            if (matCombo.SelectedItem is WindowMaterial m)
            {
                _controller.PushUndoSnapshot();
                a.Material = m;
                _controller.ApplyConfigLive();
            }
        };

        var tintOpacity = MakeSlider(0.0, 1.0, a.TintOpacity, 0.05, v =>
        {
            a.TintOpacity = v;
            _controller.ApplyConfigLive();
        });

        var maximizedOpacity = MakeSlider(0.0, 1.0, a.Rules.MaximizedOpacity, 0.05, v =>
        {
            a.Rules.MaximizedOpacity = v;
            _controller.ApplyConfigLive();
        });

        var tintPicker = new ColorPicker { Color = Color.TryParse(a.TintColor, out var tc) ? tc : Color.Parse("#12141A"), Width = 180 };
        var tintUndoCaptured = false;
        tintPicker.ColorChanged += (_, e) =>
        {
            if (!tintUndoCaptured)
            {
                _controller.PushUndoSnapshot();
                tintUndoCaptured = true;
            }
            a.TintColor = $"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}";
            _controller.ApplyConfigLive();
        };
        tintPicker.LostFocus += (_, _) => tintUndoCaptured = false;

        panel.Children.Add(MakeCard("WINDOW MATERIAL (TRANSLUCENTTB-STYLE)",
            MakeRow("Material", matCombo),
            MakeRow("Tint Color", tintPicker),
            MakeRow($"Tint Opacity ({a.TintOpacity:0.00})", tintOpacity)));

        // Dynamic rules
        panel.Children.Add(MakeCard("DYNAMIC CONTEXT RULES",
            MakeToggle("Follow OS Light / Dark Theme", a.Rules.FollowOsTheme, v => { a.Rules.FollowOsTheme = v; _controller.ApplyConfigLive(); }),
            MakeToggle("Hide tray icons in fullscreen / game mode", a.Rules.HideIconsInFullscreen, v => { a.Rules.HideIconsInFullscreen = v; _controller.ApplyConfigLive(); }),
            MakeToggle("Dim tray icons in fullscreen / game mode", a.Rules.DimInFullscreen, v => { a.Rules.DimInFullscreen = v; _controller.ApplyConfigLive(); }),
            MakeRow($"Maximized window icon opacity ({a.Rules.MaximizedOpacity:0.00})", maximizedOpacity),
            MakeToggle("Minimal polling on host battery saver", a.Rules.BatterySaverMinimal, v => { a.Rules.BatterySaverMinimal = v; _controller.ApplyConfigLive(); })));

        // Profile Export / Import
        var exportBtn = new Button { Content = "Export Profile JSON", Classes = { "blocky" } };
        exportBtn.Click += async (_, _) =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export TrayCharge Profile",
                SuggestedFileName = "traycharge-profile.json",
                DefaultExtension = "json"
            });
            if (file is not null) ProfileIO.Export(file.Path.LocalPath, _controller.Config);
        };

        var importBtn = new Button { Content = "Import Profile JSON", Classes = { "blocky" } };
        importBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import TrayCharge Profile",
                AllowMultiple = false
            });
            if (files.Count > 0)
            {
                _controller.PushUndoSnapshot();
                var msgs = ProfileIO.Import(files[0].Path.LocalPath, _controller.Config);
                _controller.RepairMessages.AddRange(msgs);
                _controller.ApplyConfigLive();
                RefreshAll();
            }
        };

        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { exportBtn, importBtn } });
        return panel;
    }

    // ---------- TAB 4: ALERTS & SAFETY ----------
    private Control BuildAlertsTab()
    {
        var al = _controller.Config.Alerts;
        var panel = new StackPanel { Spacing = 14 };

        panel.Children.Add(MakeCard("LOW-BATTERY THRESHOLDS",
            MakeRow($"Warning ({al.Warning}%)", MakeSlider(5, 80, al.Warning, 1, v => { al.Warning = (int)v; _controller.ApplyConfigLive(); })),
            MakeRow($"Critical ({al.Critical}%)", MakeSlider(2, 70, al.Critical, 1, v => { al.Critical = (int)v; _controller.ApplyConfigLive(); })),
            MakeRow($"Emergency ({al.Emergency}%)", MakeSlider(1, 60, al.Emergency, 1, v => { al.Emergency = (int)v; _controller.ApplyConfigLive(); })),
            MakeToggle("Play alert sound", al.Sound, v => { al.Sound = v; _controller.ApplyConfigLive(); }),
            MakeToggle("Suppress popups in fullscreen / game mode", al.SuppressInFullscreen, v => { al.SuppressInFullscreen = v; _controller.ApplyConfigLive(); })));

        var quietStart = CreateTimePicker(al.QuietHours.Start);
        var quietEnd = CreateTimePicker(al.QuietHours.End);
        var quietStartUndoCaptured = false;
        var quietEndUndoCaptured = false;
        quietStart.SelectedTimeChanged += (_, _) =>
        {
            if (quietStart.SelectedTime is not TimeSpan time) return;
            if (!quietStartUndoCaptured)
            {
                _controller.PushUndoSnapshot();
                quietStartUndoCaptured = true;
            }
            al.QuietHours.Start = time.ToString(@"hh\:mm", System.Globalization.CultureInfo.InvariantCulture);
            _controller.ApplyConfigLive();
        };
        quietEnd.SelectedTimeChanged += (_, _) =>
        {
            if (quietEnd.SelectedTime is not TimeSpan time) return;
            if (!quietEndUndoCaptured)
            {
                _controller.PushUndoSnapshot();
                quietEndUndoCaptured = true;
            }
            al.QuietHours.End = time.ToString(@"hh\:mm", System.Globalization.CultureInfo.InvariantCulture);
            _controller.ApplyConfigLive();
        };
        quietStart.LostFocus += (_, _) => quietStartUndoCaptured = false;
        quietEnd.LostFocus += (_, _) => quietEndUndoCaptured = false;

        panel.Children.Add(MakeCard("QUIET HOURS & BATTERY HEALTH",
            MakeToggle("Enable quiet hours", al.QuietHours.Enabled, v => { al.QuietHours.Enabled = v; _controller.ApplyConfigLive(); }),
            MakeRow("Quiet hours start", quietStart),
            MakeRow("Quiet hours end", quietEnd),
            MakeRow($"Overcharge reminder ({al.OverchargeReminderMinutes} min)", MakeSlider(0, 480, al.OverchargeReminderMinutes, 15, v => { al.OverchargeReminderMinutes = (int)v; _controller.ApplyConfigLive(); })),
            MakeRow($"Abnormal drain ({al.DrainPctIn5Min}% in 5m)", MakeSlider(5, 60, al.DrainPctIn5Min, 5, v => { al.DrainPctIn5Min = (int)v; _controller.ApplyConfigLive(); })),
            MakeRow($"Stuck reading ({al.StuckReadingHours} h)", MakeSlider(1, 48, al.StuckReadingHours, 1, v => { al.StuckReadingHours = (int)v; _controller.ApplyConfigLive(); }))));

        var logText = _controller.RecentAlerts.Count == 0
            ? "No alerts raised yet."
            : string.Join(Environment.NewLine, _controller.RecentAlerts.Select(a => $"{a.Timestamp:HH:mm:ss} [{a.Level}/{a.Delivery}] {a.Message}"));
        panel.Children.Add(MakeCard("RECENT ALERTS",
            new TextBox { Text = logText, IsReadOnly = true, AcceptsReturn = true, Height = 160, FontFamily = new FontFamily("Consolas,Monospace"), FontSize = 11 }));

        var healthPath = Path.Combine(_controller.Paths.LogsDir, "battery-health.csv");
        var healthText = "No battery health samples recorded yet.";
        try
        {
            if (File.Exists(healthPath))
                healthText = string.Join(Environment.NewLine, File.ReadLines(healthPath).TakeLast(100));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            healthText = "Battery health history is temporarily unavailable.";
        }
        panel.Children.Add(MakeCard("BATTERY HEALTH HISTORY (LAST 100 ROWS)",
            new TextBox { Text = healthText, IsReadOnly = true, AcceptsReturn = true, Height = 180, FontFamily = new FontFamily("Consolas,Monospace"), FontSize = 10 }));

        return panel;
    }

    private static TimePicker CreateTimePicker(string time)
    {
        TimeSpan? selected = TimeOnly.TryParse(time, out var parsed) ? parsed.ToTimeSpan() : null;
        return new TimePicker
        {
            SelectedTime = selected,
            ClockIdentifier = "24HourClock",
            MinuteIncrement = 5,
            Width = 180
        };
    }

    // ---------- TAB 5: GENERAL & DIAGNOSTICS ----------
    private Control BuildGeneralTab()
    {
        var g = _controller.Config.General;
        var panel = new StackPanel { Spacing = 14 };
        var headsetBridgeInstalled = _controller.DeviceManager.Providers
            .OfType<HeadsetControlProvider>()
            .Any(provider => provider.IsSupported);

        var startupLabel = OperatingSystem.IsWindows()
            ? "Start with Windows (minimized)"
            : OperatingSystem.IsLinux()
                ? "Start at Linux login (minimized)"
                : OperatingSystem.IsMacOS()
                    ? "Start at macOS login (minimized)"
                    : "Start with OS (unsupported on this platform)";
        var startupToggle = MakeToggle(
            startupLabel,
            g.StartWithOS,
            v => { g.StartWithOS = v; _controller.ApplyConfigLive(); });
        // Enabled in safe mode too: a crash-looping autostart must stay disableable.
        startupToggle.IsEnabled = OperatingSystem.IsWindows() || StartupManager.IsSupported;

        panel.Children.Add(MakeCard("GENERAL",
            startupToggle,
            MakeToggle("Start minimized to tray", g.StartMinimized, v => { g.StartMinimized = v; _controller.ApplyConfigLive(); }),
            MakeToggle("Enable Demo / Simulated devices", g.DemoDevices, v => { g.DemoDevices = v; _controller.ApplyConfigLive(); RefreshAll(); }),
            MakeRow($"Base Poll ({g.BasePollMs / 1000}s)", MakeSlider(5, 300, g.BasePollMs / 1000.0, 5, v => { g.BasePollMs = (int)v * 1000; _controller.ApplyConfigLive(); })),
            MakeRow($"Stale Grace ({g.StaleGraceMinutes} min)", MakeSlider(0, 120, g.StaleGraceMinutes, 5, v => { g.StaleGraceMinutes = (int)v; _controller.ApplyConfigLive(); })),
            new TextBlock
            {
                Text = headsetBridgeInstalled
                    ? "Extended headset battery support is active through HeadsetControl."
                    : "Optional: install HeadsetControl separately for battery readings from its supported gaming headsets.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.Parse("#9CA3AF"))
            },
            new TextBlock
            {
                Text = _controller.Paths.IsPortable
                    ? $"Portable Mode: ON ({_controller.Paths.RootDir})"
                    : $"Config Folder: {_controller.Paths.RootDir}",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.Parse("#9CA3AF"))
            }));

        var openFolderBtn = new Button { Content = "Open Config Folder", Classes = { "blocky" } };
        openFolderBtn.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo { FileName = _controller.Paths.RootDir, UseShellExecute = true }); } catch { }
        };
        var resetBtn = new Button { Content = "Reset Config to Defaults", Classes = { "blocky" } };
        resetBtn.Click += (_, _) =>
        {
            _controller.PushUndoSnapshot();
            _controller.Config.Appearance = new AppearanceConfig();
            _controller.Config.Alerts = new AlertsConfig();
            _controller.Config.Groups.Clear();
            _controller.ApplyConfigLive();
            RefreshAll();
        };
        var exportConfigBtn = new Button { Content = "Export Full Config", Classes = { "blocky" } };
        exportConfigBtn.Click += async (_, _) =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Full TrayCharge Configuration",
                SuggestedFileName = "traycharge-config.json",
                DefaultExtension = "json"
            });
            if (file is not null)
                FullConfigIO.Export(file.Path.LocalPath, _controller.Config);
        };

        var importConfigBtn = new Button { Content = "Import Full Config", Classes = { "blocky" } };
        importConfigBtn.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import Full TrayCharge Configuration",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("JSON configuration") { Patterns = ["*.json"] }]
            });
            if (files.Count == 0) return;

            try
            {
                _controller.PushUndoSnapshot();
                var repairs = FullConfigIO.Import(files[0].Path.LocalPath, _controller.Config);
                _controller.RepairMessages.AddRange(repairs);
                _controller.ApplyConfigLive();
                RefreshAll();
            }
            catch (Exception ex)
            {
                _controller.RepairMessages.Add($"Config import failed: {ex.Message}");
                RefreshAll();
            }
        };
        panel.Children.Add(new WrapPanel
        {
            Children = { openFolderBtn, resetBtn, exportConfigBtn, importConfigBtn }
        });

        var repairText = _controller.RepairMessages.Count == 0
            ? "No auto-repairs recorded."
            : string.Join(Environment.NewLine, _controller.RepairMessages);
        panel.Children.Add(MakeCard("CONFIG & AUTO-REPAIR LOG",
            new TextBox { Text = repairText, IsReadOnly = true, AcceptsReturn = true, Height = 100, FontFamily = new FontFamily("Consolas,Monospace"), FontSize = 11 }));

        var diagText = string.Join(Environment.NewLine, _controller.Log.Snapshot().Reverse().Select(e => e.ToString()));
        panel.Children.Add(MakeCard("RAW DIAGNOSTICS INSPECTOR",
            new TextBox { Text = diagText, IsReadOnly = true, AcceptsReturn = true, Height = 200, FontFamily = new FontFamily("Consolas,Monospace"), FontSize = 11 }));

        return panel;
    }

    // ---------- RIGHT DOCKED LIVE INSPECTOR ----------
    private void RefreshInspector()
    {
        _inspectorPanel.Children.Clear();

        if (_selectedGroupId is not null)
        {
            var grp = _controller.Config.Groups.FirstOrDefault(g => g.Id == _selectedGroupId);
            if (grp is not null)
            {
                BuildGroupInspector(grp);
                return;
            }
        }

        if (_selectedDeviceId is not null)
        {
            var dev = _controller.GetVisibleDevices().FirstOrDefault(d => d.Id == _selectedDeviceId);
            if (dev is not null)
            {
                BuildDeviceInspector(dev);
                return;
            }
        }

        BuildAppearanceInspector();
    }

    private void BuildDeviceInspector(Device d)
    {
        if (!_controller.Config.Devices.TryGetValue(d.Id, out var ds))
        {
            ds = new DeviceSettings();
            _controller.Config.Devices[d.Id] = ds;
        }

        _inspectorPanel.Children.Add(new TextBlock { Text = d.Name, FontWeight = FontWeight.Bold, FontSize = 13 });
        _inspectorPanel.Children.Add(new TextBlock { Text = $"ID: {d.Id}", FontSize = 10, Foreground = Brushes.Gray });

        var aliasBox = new TextBox { Text = ds.Alias ?? "", Watermark = "Custom alias" };
        var aliasUndoCaptured = false;
        aliasBox.TextChanged += (_, _) =>
        {
            if (!aliasUndoCaptured)
            {
                _controller.PushUndoSnapshot();
                aliasUndoCaptured = true;
            }
            ds.Alias = string.IsNullOrWhiteSpace(aliasBox.Text) ? null : aliasBox.Text;
            _controller.ApplyConfigLive();
        };
        aliasBox.LostFocus += (_, _) => aliasUndoCaptured = false;
        _inspectorPanel.Children.Add(MakeRow("Alias", aliasBox));
        _inspectorPanel.Children.Add(MakeToggle("Hidden from tray", ds.Hidden, v => { ds.Hidden = v; _controller.ApplyConfigLive(); }));

        // Category override: lets users fix misdetected device types (glyph + labeling follow it).
        var catItems = new List<string> { "Auto" };
        catItems.AddRange(Enum.GetNames<DeviceCategory>());
        var catCombo = new ComboBox
        {
            ItemsSource = catItems,
            SelectedItem = string.IsNullOrWhiteSpace(ds.CategoryOverride) ? "Auto" : ds.CategoryOverride
        };
        catCombo.SelectionChanged += (_, _) =>
        {
            if (catCombo.SelectedItem is not string sel) return;
            _controller.PushUndoSnapshot();
            ds.CategoryOverride = sel == "Auto" ? null : sel;
            _controller.ApplyConfigLive();
        };
        _inspectorPanel.Children.Add(MakeRow("Category override", catCombo));

        _inspectorPanel.Children.Add(BuildCustomIconEditor(ds.CustomIconPath, path => ds.CustomIconPath = path));

        var customLow = MakeSlider(5, 60, ds.LowThreshold ?? _controller.Config.Alerts.Warning, 1, v =>
        {
            ds.LowThreshold = (int)v;
            _controller.ApplyConfigLive();
        });
        _inspectorPanel.Children.Add(MakeRow($"Low alert ({ds.LowThreshold ?? _controller.Config.Alerts.Warning}%)", customLow));
    }

    private void BuildGroupInspector(TrayGroup grp)
    {
        _inspectorPanel.Children.Add(new TextBlock { Text = "GROUP PROPERTIES", FontWeight = FontWeight.Bold, FontSize = 12 });

        var nameBox = new TextBox { Text = grp.Name };
        var nameUndoCaptured = false;
        nameBox.TextChanged += (_, _) =>
        {
            if (!nameUndoCaptured)
            {
                _controller.PushUndoSnapshot();
                nameUndoCaptured = true;
            }
            grp.Name = string.IsNullOrWhiteSpace(nameBox.Text) ? "Group" : nameBox.Text;
            _controller.ApplyConfigLive();
        };
        nameBox.LostFocus += (_, _) => nameUndoCaptured = false;
        _inspectorPanel.Children.Add(MakeRow("Name", nameBox));
        _inspectorPanel.Children.Add(BuildCustomIconEditor(grp.CustomIconPath, path => grp.CustomIconPath = path));

        var layoutCombo = new ComboBox { ItemsSource = Enum.GetValues<GroupLayout>(), SelectedItem = grp.Layout };
        layoutCombo.SelectionChanged += (_, _) =>
        {
            if (layoutCombo.SelectedItem is GroupLayout l)
            {
                _controller.PushUndoSnapshot();
                grp.Layout = l;
                _controller.ApplyConfigLive();
                RefreshPreviewBanner();
            }
        };
        _inspectorPanel.Children.Add(MakeRow("Layout", layoutCombo));

        var styleCombo = new ComboBox { ItemsSource = Enum.GetValues<IconStyle>(), SelectedItem = grp.Style };
        styleCombo.SelectionChanged += (_, _) =>
        {
            if (styleCombo.SelectedItem is IconStyle s)
            {
                _controller.PushUndoSnapshot();
                grp.Style = s;
                _controller.ApplyConfigLive();
                RefreshPreviewBanner();
            }
        };
        _inspectorPanel.Children.Add(MakeRow("Icon Style", styleCombo));

        // ShowPercent is honored by the renderer: text-centric styles drop the number
        // (or fall back to glyph + fill) when this is off; presets rely on it too.
        _inspectorPanel.Children.Add(MakeToggle("Show percentage text", grp.ShowPercent, v =>
        {
            _controller.PushUndoSnapshot();
            grp.ShowPercent = v;
            _controller.ApplyConfigLive();
            RefreshPreviewBanner();
        }));

        // Device-shaped variants render the device's own silhouette (mouse, keyboard,
        // gamepad, headset, earbud, case, laptop, stylus) combined with the fill level
        // instead of a generic battery container. Categories without a dedicated glyph
        // (plain batteries / "other") keep the standard battery look automatically.
        _inspectorPanel.Children.Add(MakeToggle("Device-shaped icon (glyph + fill per device type)", grp.UseDeviceIcon, v =>
        {
            _controller.PushUndoSnapshot();
            grp.UseDeviceIcon = v;
            _controller.ApplyConfigLive();
            RefreshPreviewBanner();
        }));
    }

    private Control BuildCustomIconEditor(string? path, Action<string?> setPath)
    {
        var current = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(path) ? "Using built-in icon" : $"Custom icon: {Path.GetFileName(path)}",
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.Parse("#9CA3AF"))
        };
        var choose = new Button { Content = string.IsNullOrWhiteSpace(path) ? "Import PNG / SVG" : "Change Custom Icon", Classes = { "blocky" }, IsEnabled = !_controller.IsSafeMode };
        choose.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a custom icon",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("PNG or SVG icons") { Patterns = ["*.png", "*.svg"] }]
            });
            if (files.Count == 0) return;

            _controller.PushUndoSnapshot();
            setPath(files[0].Path.LocalPath);
            _controller.ApplyConfigLive();
            RefreshInspector();
        };

        var clear = new Button { Content = "Use Built-in", Classes = { "blocky" }, IsEnabled = !string.IsNullOrWhiteSpace(path) && !_controller.IsSafeMode };
        clear.Click += (_, _) =>
        {
            _controller.PushUndoSnapshot();
            setPath(null);
            _controller.ApplyConfigLive();
            RefreshInspector();
        };

        return new StackPanel
        {
            Spacing = 5,
            Children =
            {
                new TextBlock { Text = "CUSTOM ICON", Classes = { "section-header" } },
                current,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { choose, clear } }
            }
        };
    }

    private StackPanel MakeColorRow(string label, string hex, Action<string> setColor)
    {
        var picker = new ColorPicker
        {
            Color = Color.TryParse(hex, out var color) ? color : Color.Parse("#9CA3AF"),
            Width = 180
        };
        var undoCaptured = false;
        picker.ColorChanged += (_, e) =>
        {
            if (!undoCaptured)
            {
                _controller.PushUndoSnapshot();
                undoCaptured = true;
            }
            setColor($"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}");
            _controller.ApplyConfigLive();
        };
        picker.LostFocus += (_, _) => undoCaptured = false;
        return MakeRow(label, picker);
    }

    private void BuildAppearanceInspector()
    {
        var a = _controller.Config.Appearance;
        _inspectorPanel.Children.Add(new TextBlock { Text = "ICON GEOMETRY & STATE", FontWeight = FontWeight.Bold, FontSize = 12 });

        _inspectorPanel.Children.Add(MakeRow($"Padding ({a.Padding}px)", MakeSlider(0, 6, a.Padding, 1, v => { a.Padding = (int)v; _controller.ApplyConfigLive(); })));
        _inspectorPanel.Children.Add(MakeRow($"Offset X ({a.OffsetX}px)", MakeSlider(-4, 4, a.OffsetX, 1, v => { a.OffsetX = (int)v; _controller.ApplyConfigLive(); })));
        _inspectorPanel.Children.Add(MakeRow($"Corner Radius ({a.CornerRadius}px)", MakeSlider(0, 4, a.CornerRadius, 1, v => { a.CornerRadius = (int)v; _controller.ApplyConfigLive(); })));
        _inspectorPanel.Children.Add(MakeRow($"Stroke ({a.StrokeWidth:0.0})", MakeSlider(0, 2.5, a.StrokeWidth, 0.5, v => { a.StrokeWidth = v; _controller.ApplyConfigLive(); })));
        _inspectorPanel.Children.Add(MakeRow($"Glow ({a.GlowStrength:0.0})", MakeSlider(0, 1, a.GlowStrength, 0.1, v => { a.GlowStrength = v; _controller.ApplyConfigLive(); })));
        _inspectorPanel.Children.Add(MakeToggle("Pixel-snap small icons", a.PixelSnap, v => { a.PixelSnap = v; _controller.ApplyConfigLive(); }));
        _inspectorPanel.Children.Add(MakeToggle("Animate charging pulse", a.AnimateCharging, v => { a.AnimateCharging = v; _controller.ApplyConfigLive(); }));
    }

    // ---------- UI HELPERS ----------
    private static Border MakeCard(string header, params Control[] children)
    {
        var sp = new StackPanel { Spacing = 8 };
        sp.Children.Add(new TextBlock { Text = header, Classes = { "section-header" } });
        foreach (var c in children) sp.Children.Add(c);
        return new Border { Classes = { "card" }, Child = sp };
    }

    private static StackPanel MakeRow(string label, Control control)
    {
        var title = new TextBlock
        {
            Text = label,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#D1D5DB"))
        };

        if (control is Slider slider)
        {
            var open = label.IndexOf('(');
            var close = label.LastIndexOf(')');
            if (open >= 0 && close > open)
            {
                var inside = label[(open + 1)..close];
                var numericLength = 0;
                while (numericLength < inside.Length &&
                       (char.IsDigit(inside[numericLength]) || inside[numericLength] is '.' or '-' or '+'))
                    numericLength++;

                if (numericLength > 0 && double.TryParse(inside[..numericLength],
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out _))
                {
                    var dot = inside[..numericLength].IndexOf('.');
                    var decimals = dot >= 0 ? numericLength - dot - 1 : 0;
                    var suffix = inside[numericLength..];
                    slider.ValueChanged += (_, e) =>
                    {
                        var valueText = e.NewValue.ToString($"F{decimals}", System.Globalization.CultureInfo.InvariantCulture);
                        title.Text = $"{label[..(open + 1)]}{valueText}{suffix}{label[close..]}";
                    };
                }
            }
        }

        return new StackPanel
        {
            Spacing = 3,
            Children = { title, control }
        };
    }

    private ToggleSwitch MakeToggle(string label, bool value, Action<bool> onChanged)
    {
        var ts = new ToggleSwitch { Content = label, IsChecked = value, FontSize = 12 };
        ts.IsCheckedChanged += (_, _) =>
        {
            _controller.PushUndoSnapshot();
            onChanged(ts.IsChecked == true);
        };
        return ts;
    }

    private Slider MakeSlider(double min, double max, double val, double tick, Action<double> onChanged)
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = Math.Clamp(val, min, max), TickFrequency = tick, IsSnapToTickEnabled = true };
        var editOpen = false;
        void BeginEdit()
        {
            if (editOpen) return;
            _controller.PushUndoSnapshot();
            editOpen = true;
        }
        void EndEdit() => editOpen = false;

        s.PointerPressed += (_, _) => BeginEdit();
        s.PointerReleased += (_, _) => EndEdit();
        s.PointerCaptureLost += (_, _) => EndEdit();
        s.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
                BeginEdit();
        };
        s.KeyUp += (_, _) => EndEdit();
        s.ValueChanged += (_, e) =>
        {
            BeginEdit();
            onChanged(e.NewValue);
        };
        return s;
    }

    private static Button MakeSmallBtn(string text, Action onClick)
    {
        var b = new Button { Content = text, Classes = { "blocky" }, Padding = new Thickness(7, 3), FontSize = 11 };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static Button MakeButton(string text, string cls, Action onClick, Dock dock)
    {
        var b = new Button { Content = text, Classes = { cls } };
        b.Click += (_, _) => onClick();
        DockPanel.SetDock(b, dock);
        return b;
    }
}
