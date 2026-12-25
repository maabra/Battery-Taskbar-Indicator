using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using TrayCharge.Core.Config;
using TrayCharge.Core.Devices;

namespace TrayCharge.App;

public sealed partial class SettingsWindow
{
    private static readonly DataFormat<string> DeviceIdFormat = DataFormat.CreateStringApplicationFormat("traycharge-device-id");

    private Control BuildGroupsTab()
    {
        var devices = _controller.GetDevices();
        var config = _controller.Config;

        var create = Form.Button("+ New group", () => CreateGroup(devices), "accent");
        create.IsEnabled = devices.Count > 0;
        DockPanel.SetDock(create, Dock.Right);
        var panel = new StackPanel
        {
            Spacing = 14,
            Children = { new DockPanel { Children = { create, Form.Heading("TRAY ICONS") } } }
        };

        if (config.Groups.Count == 0)
        {
            panel.Children.Add(BuildAutomaticIconsCard("Every connected device has its own tray icon. Create a group to show several devices in one icon."));
            return panel;
        }

        var pool = new WrapPanel();
        foreach (var device in devices) pool.Children.Add(BuildDeviceChip(device));
        panel.Children.Add(Form.Card("DRAG A DEVICE ONTO A GROUP", pool));

        for (var i = 0; i < config.Groups.Count; i++) panel.Children.Add(BuildGroupCard(config.Groups[i], i, devices));

        panel.Children.Add(Form.Toggle("Also show an icon for each device that is in no group", config.Appearance.ShowUngroupedDevices, value =>
        {
            Edit("ungrouped", () => config.Appearance.ShowUngroupedDevices = value);
            RefreshContent();
        }));
        if (config.Appearance.ShowUngroupedDevices) panel.Children.Add(BuildAutomaticIconsCard(null));
        return panel;
    }

    /// <summary>The look of the icons that TrayCharge creates by itself.</summary>
    private Border BuildAutomaticIconsCard(string? intro)
    {
        var a = _controller.Config.Appearance;
        var rows = new List<Control>();
        if (intro is not null) rows.Add(Form.Hint(intro));
        rows.Add(Form.Row("Icon style", Form.Choice(a.DefaultStyle, value =>
        {
            Edit("auto-style", () => a.DefaultStyle = value);
            RefreshContent();
        })));
        rows.Add(Form.PercentToggle(GroupLayout.Single, a.DefaultStyle, a.DefaultShowPercent, value => Edit("auto-percent", () => a.DefaultShowPercent = value)));
        rows.Add(Form.Toggle("Draw the shape of the device", a.DefaultUseDeviceIcon, value => Edit("auto-shape", () => a.DefaultUseDeviceIcon = value)));
        return Form.Card("AUTOMATIC ICONS", [.. rows]);
    }

    private void CreateGroup(IReadOnlyList<Device> devices)
    {
        var config = _controller.Config;
        var a = config.Appearance;
        var free = devices.Where(d => !config.Groups.Any(g => g.DeviceIds.Contains(d.Id))).ToList();
        var group = new TrayGroup
        {
            Name = $"Group {config.Groups.Count + 1}",
            Layout = GroupLayout.SideBySide,
            Style = a.DefaultStyle,
            ShowPercent = a.DefaultShowPercent,
            UseDeviceIcon = a.DefaultUseDeviceIcon,
            DeviceIds = (free.Count > 0 ? free : devices).Take(2).Select(d => d.Id).ToList()
        };
        Edit($"new-group:{group.Id}", () =>
        {
            // The other devices keep the icons they had before there was a group.
            if (config.Groups.Count == 0) a.ShowUngroupedDevices = true;
            config.Groups.Add(group);
        });
        Select(groupId: group.Id);
    }

    private Border BuildDeviceChip(Device device)
    {
        var chip = new Border
        {
            Classes = { "chip" },
            Margin = new Thickness(0, 0, 6, 6),
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Child = new TextBlock { Text = $"{device.DisplayName}  {Ui.LevelText(device)}", FontSize = 12 }
        };
        chip.PointerPressed += async (_, e) =>
        {
            if (!e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed) return;
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(DeviceIdFormat, device.Id));
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Copy);
            PointerUp(); // the drag swallows the release
        };
        return chip;
    }

    private Border BuildGroupCard(TrayGroup group, int index, IReadOnlyList<Device> devices)
    {
        var members = group.DeviceIds.Select(id => devices.FirstOrDefault(d => d.Id == id)).OfType<Device>().ToList();
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Top,
            [DockPanel.DockProperty] = Dock.Right,
            Children =
            {
                SmallButton("↑", "Move up", index > 0, () => MoveGroup(index, -1)),
                SmallButton("↓", "Move down", index < _controller.Config.Groups.Count - 1, () => MoveGroup(index, 1)),
                SmallButton("Delete", $"Delete {group.Name}", true, () =>
                {
                    Edit($"delete:{group.Id}", () => _controller.Config.Groups.Remove(group));
                    Select();
                    ShowStatus($"Deleted “{group.Name}”. Undo brings it back.");
                })
            }
        };

        var icon = Ui.IconImage(RenderIcon(group, members, 32, dark: true), 32);
        icon.Margin = new Thickness(0, 0, 10, 0);
        var select = Form.Button("", () => Select(groupId: group.Id), "plain");
        select.HorizontalAlignment = HorizontalAlignment.Stretch;
        select.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                icon,
                new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = group.Name, FontWeight = FontWeight.Bold, FontSize = 13 },
                        new TextBlock { Text = $"{Form.Friendly(group.Layout)} · {Form.Friendly(group.Style)}", FontSize = 11, Foreground = Ui.Muted }
                    }
                }
            }
        };

        var list = new StackPanel { Spacing = 4 };
        foreach (var id in group.DeviceIds)
        {
            var remove = SmallButton("✕", "Remove from the group", true, () =>
            {
                Edit($"remove:{group.Id}:{id}", () => group.DeviceIds.Remove(id));
                RefreshAll();
            });
            DockPanel.SetDock(remove, Dock.Right);
            var member = members.FirstOrDefault(d => d.Id == id);
            var name = member?.DisplayName ?? _controller.Config.Devices.GetValueOrDefault(id)?.Alias ?? "Device that is not connected";
            list.Children.Add(new DockPanel { Children = { remove, new TextBlock { Text = name, FontSize = 12, Foreground = member is null ? Ui.Muted : Ui.Text, VerticalAlignment = VerticalAlignment.Center } } });
        }

        var card = new Border
        {
            Classes = { _selectedGroupId == group.Id ? "card-selected" : "card" },
            Child = new StackPanel { Spacing = 10, Children = { new DockPanel { Children = { actions, select } }, list } }
        };

        var addable = devices.Where(d => !group.DeviceIds.Contains(d.Id)).ToList();
        if (addable.Count > 0)
        {
            var add = Form.Choice(addable.Select(d => (d.Id, d.DisplayName)).ToList(), "", id => AddToGroup(group, id));
            add.PlaceholderText = "+ Add a device";
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Width = 200;
            ((StackPanel)card.Child).Children.Add(add);
        }

        DragDrop.SetAllowDrop(card, true);
        card.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetValue(DeviceIdFormat) is { } id) AddToGroup(group, id);
        });
        return card;
    }

    private void AddToGroup(TrayGroup group, string deviceId)
    {
        if (group.DeviceIds.Contains(deviceId)) return;
        Edit($"add:{group.Id}:{deviceId}", () => group.DeviceIds.Add(deviceId));
        RefreshAll();
    }

    private void MoveGroup(int index, int delta)
    {
        var groups = _controller.Config.Groups;
        Edit($"move:{index}:{delta}", () => (groups[index], groups[index + delta]) = (groups[index + delta], groups[index]));
        RefreshAll();
    }

    private static Button SmallButton(string text, string tip, bool enabled, Action onClick)
    {
        var button = Form.Button(text, onClick, "blocky", tip);
        button.Padding = new Thickness(7, 3);
        button.FontSize = 11;
        button.IsEnabled = enabled;
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        return button;
    }

    private void BuildGroupInspector(TrayGroup group)
    {
        void Change(string key, Action change) => Edit($"group:{group.Id}:{key}", change);

        _inspector.Children.Add(Form.Heading("GROUP"));
        var name = new TextBox { Text = group.Name, FontSize = 12 };
        name.TextChanged += (_, _) => Change("name", () => group.Name = string.IsNullOrWhiteSpace(name.Text) ? "Group" : name.Text);
        name.LostFocus += (_, _) => RefreshContent();
        _inspector.Children.Add(Form.Row("Name", name));

        _inspector.Children.Add(Form.Row("Layout", Form.Choice(group.Layout, value =>
        {
            Change("layout", () => group.Layout = value);
            RefreshContent();
            RefreshInspector();
        })));
        var shown = group.Layout switch
        {
            GroupLayout.Single => "Shows the first device only.",
            GroupLayout.Carousel => "Switches to the next device every three seconds.",
            _ => "Shows up to four devices at once."
        };
        _inspector.Children.Add(Form.Hint(shown));

        _inspector.Children.Add(Form.Row("Icon style", Form.Choice(group.Style, value =>
        {
            Change("style", () => group.Style = value);
            RefreshContent();
            RefreshInspector();
        })));
        _inspector.Children.Add(Form.PercentToggle(group.Layout, group.Style, group.ShowPercent, value =>
        {
            Change("percent", () => group.ShowPercent = value);
            RefreshContent();
        }));
        _inspector.Children.Add(Form.Toggle("Draw the shape of the device", group.UseDeviceIcon, value =>
        {
            Change("shape", () => group.UseDeviceIcon = value);
            RefreshContent();
        }));
        _inspector.Children.Add(BuildCustomIconEditor(group.CustomIconPath, path => Change("icon", () => group.CustomIconPath = path)));
    }
}
