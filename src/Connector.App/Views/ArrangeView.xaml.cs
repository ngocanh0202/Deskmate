using System.ComponentModel;
using Connector.App.ViewModels;
using Connector.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;

namespace Connector.App.Views;

/// <summary>This machine with the others around it. Drag one, or press an arrow key on it, to tell where it stands.</summary>
public sealed partial class ArrangeView : UserControl
{
    readonly Rectangle[] _slots;
    PcViewModel? _vm;
    PlacedMachine[] _machines = [];
    MachineMap? _map;
    MachineBox? _dragged;
    Point _grip;

    public ArrangeView()
    {
        InitializeComponent();
        _slots = [LeftSlot, RightSlot, TopSlot, BottomSlot]; // in the order of Side
        foreach (var slot in _slots) slot.StrokeDashArray = [4, 3]; // one in a style would not be shared by all
        foreach (var box in new[] { First, Second })
        {
            box.IsTabStop = true;
            box.ManipulationMode = ManipulationModes.None; // a finger drags the box, not the page
            box.PointerPressed += OnPressed;
            box.PointerMoved += OnMoved;
            box.PointerReleased += OnReleased;
            box.PointerCaptureLost += (_, _) => { if (_dragged is null) return; _dragged = null; Draw(); };
            box.KeyDown += OnKey;
        }
        Unloaded += (_, _) => { if (_vm is not null) _vm.PropertyChanged -= OnChanged; };
    }

    public PcViewModel? Vm
    {
        get => _vm;
        set
        {
            if (_vm == value) return;
            if (_vm is not null) _vm.PropertyChanged -= OnChanged;
            _vm = value;
            if (_vm is not null) _vm.PropertyChanged += OnChanged;
            Draw();
        }
    }

    void OnChanged(object? s, PropertyChangedEventArgs e) => Draw();
    void OnSize(object s, SizeChangedEventArgs e) => Draw();

    void Draw()
    {
        if (_vm is null || Area.ActualWidth < 100) return;
        _machines = _vm.PlacedMachines;
        Places.Text = _vm.PlacesText;
        // Never hidden for a moment: a hidden box loses the keyboard focus.
        foreach (var box in new[] { First, Second }) box.Visibility = _machines.Any(m => BoxOf(m) == box) ? Visibility.Visible : Visibility.Collapsed;
        if (_machines.Length == 0) return;
        _map = new(Area.ActualWidth, Area.ActualHeight, _vm.OwnLayout, _machines.Select(m => m.Layout).ToArray());
        Put(Here, _map.Center);
        Here.Show("Máy này", "Máy này", connected: true, _vm.MouseIsHere);
        for (int i = 0; i < _machines.Length; i++)
        {
            var (m, box) = (_machines[i], BoxOf(_machines[i]));
            box.Show(m.Name, $"{m.Name} {PcViewModel.PlaceName(m.Side)}. Bấm phím mũi tên để dời.", m.Connected, m.HasMouse);
            if (box != _dragged) Put(box, _map.Place(i, m.Side));
        }
        int shown = _dragged is null ? 0 : IndexOf(_dragged);
        foreach (var side in Enum.GetValues<Side>()) Put(_slots[(int)side], _map.Place(Math.Max(0, shown), side));
        for (int i = 0; i < _slots.Length; i++)
            _slots[i].Visibility = _machines.Any(m => (int)m.Side == i && BoxOf(m) != _dragged) ? Visibility.Collapsed : Visibility.Visible;
        if (_dragged is null) Target.Visibility = Visibility.Collapsed;
    }

    MachineBox BoxOf(PlacedMachine m) => m.Second ? Second : First;
    int IndexOf(MachineBox box) => Array.FindIndex(_machines, m => BoxOf(m) == box);

    static void Put(FrameworkElement e, MapBox b)
    {
        (e.Width, e.Height) = (b.Width, b.Height);
        Canvas.SetLeft(e, b.X); Canvas.SetTop(e, b.Y);
    }

    Side? SideOf(MachineBox box) => _map?.SideAt(Canvas.GetLeft(box) + box.Width / 2, Canvas.GetTop(box) + box.Height / 2);

    void OnPressed(object s, PointerRoutedEventArgs e)
    {
        var box = (MachineBox)s;
        if (_dragged is not null || !e.GetCurrentPoint(box).Properties.IsLeftButtonPressed || !box.CapturePointer(e.Pointer)) return;
        (_dragged, _grip) = (box, e.GetCurrentPoint(box).Position);
        Canvas.SetZIndex(First, box == First ? 1 : 0); Canvas.SetZIndex(Second, box == Second ? 1 : 0);
        box.Focus(FocusState.Pointer);
        Draw();
        e.Handled = true;
    }

    void OnMoved(object s, PointerRoutedEventArgs e)
    {
        if (_dragged is null || !ReferenceEquals(s, _dragged) || _map is null) return;
        var p = e.GetCurrentPoint(Area).Position;
        Canvas.SetLeft(_dragged, Math.Clamp(p.X - _grip.X, 0, Math.Max(0, Area.ActualWidth - _dragged.Width)));
        Canvas.SetTop(_dragged, Math.Clamp(p.Y - _grip.Y, 0, Math.Max(0, Area.ActualHeight - _dragged.Height)));
        int i = IndexOf(_dragged);
        if (i >= 0 && SideOf(_dragged) is { } side) { Put(Target, _map.Place(i, side)); Target.Visibility = Visibility.Visible; }
        else Target.Visibility = Visibility.Collapsed;
        e.Handled = true;
    }

    void OnReleased(object s, PointerRoutedEventArgs e)
    {
        if (_dragged is null || !ReferenceEquals(s, _dragged)) return;
        var (box, side) = (_dragged, SideOf(_dragged));
        _dragged = null;
        box.ReleasePointerCapture(e.Pointer);
        if (side is { } to) _vm?.Place(box == Second, to);
        Draw();
        e.Handled = true;
    }

    void OnKey(object s, KeyRoutedEventArgs e)
    {
        Side? to = e.Key switch { VirtualKey.Left => Side.Left, VirtualKey.Right => Side.Right, VirtualKey.Up => Side.Top, VirtualKey.Down => Side.Bottom, _ => null };
        if (to is not { } side || _dragged is not null) return;
        _vm?.Place(ReferenceEquals(s, Second), side);
        Draw();
        e.Handled = true;
    }
}
