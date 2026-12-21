using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;

namespace NavaPlayer.Controls;

public partial class SeekBar
{
    protected override AutomationPeer OnCreateAutomationPeer() => new SeekPeer(this);

    private double _lastReportedTime = -1, _lastReportedMax = -1;
    private void NotifyAccessibleTime()
    {
        if (Math.Floor(Value) == _lastReportedTime && Maximum == _lastReportedMax) return;
        if (UIElementAutomationPeer.FromElement(this) is not SeekPeer peer) return;
        if (Maximum != _lastReportedMax)
            peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.MaximumProperty, _lastReportedMax, Maximum);
        peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, _lastReportedTime, Value);
        _lastReportedTime = Math.Floor(Value);
        _lastReportedMax = Maximum;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Maximum <= 0 || e.Handled) return;
        double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 1 : SettingsService.Current.SeekStepSeconds;
        double? destination = e.Key switch
        {
            Key.Home => 0, Key.End => Maximum,
            Key.Right or Key.Up => Value + step, Key.Left or Key.Down => Value - step,
            Key.PageUp => Value + 30, Key.PageDown => Value - 30, _ => null
        };
        if (destination is not double time) return;
        SeekRequested?.Invoke(Math.Clamp(time, 0, Maximum), true);
        e.Handled = true;
    }

    private sealed class SeekPeer(SeekBar bar) : FrameworkElementAutomationPeer(bar), IRangeValueProvider
    {
        protected override string GetClassNameCore() => "SeekBar";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override string GetHelpTextCore() => Fa.Time(Value) + L.T(" از ", " of ") + Fa.Time(Maximum);
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);
        public double Value => bar.Value;
        public double Minimum => 0;
        public double Maximum => Math.Max(0, bar.Maximum);
        public double SmallChange => SettingsService.Current.SeekStepSeconds;
        public double LargeChange => 30;
        public bool IsReadOnly => Maximum <= 0 || !bar.IsEnabled;
        public void SetValue(double value)
        {
            if (IsReadOnly) throw new ElementNotEnabledException();
            if (!double.IsFinite(value) || value < 0 || value > Maximum) throw new ArgumentOutOfRangeException(nameof(value));
            bar.SeekRequested?.Invoke(value, true);
        }
    }
}
