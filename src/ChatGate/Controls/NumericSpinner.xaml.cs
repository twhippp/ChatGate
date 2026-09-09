using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ChatGate.Controls;

public partial class NumericSpinner : UserControl
{
    public static readonly RoutedEvent ValueChangedEvent =
        EventManager.RegisterRoutedEvent("ValueChanged", RoutingStrategy.Bubble,
            typeof(RoutedPropertyChangedEventHandler<double>), typeof(NumericSpinner));

    public event RoutedPropertyChangedEventHandler<double> ValueChanged
    {
        add => AddHandler(ValueChangedEvent, value);
        remove => RemoveHandler(ValueChangedEvent, value);
    }

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(NumericSpinner),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(NumericSpinner),
            new PropertyMetadata(0.0));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(NumericSpinner),
            new PropertyMetadata(100.0));

    public static readonly DependencyProperty StepProperty =
        DependencyProperty.Register(nameof(Step), typeof(double), typeof(NumericSpinner),
            new PropertyMetadata(1.0));

    public static readonly DependencyProperty FormatProperty =
        DependencyProperty.Register(nameof(Format), typeof(string), typeof(NumericSpinner),
            new PropertyMetadata("G"));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public string Format
    {
        get => (string)GetValue(FormatProperty);
        set => SetValue(FormatProperty, value);
    }

    public NumericSpinner()
    {
        InitializeComponent();
        Loaded += (_, _) => SyncText();
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NumericSpinner ns && !ns._suppressUpdate)
        {
            ns.SyncText();
            ns.RaiseEvent(new RoutedPropertyChangedEventArgs<double>(
                (double)e.OldValue, (double)e.NewValue, ValueChangedEvent));
        }
    }

    private bool _suppressUpdate;

    private void SyncText()
    {
        _suppressUpdate = true;
        ValueBox.Text = Value.ToString(Format, CultureInfo.InvariantCulture);
        _suppressUpdate = false;
    }

    private void Up_Click(object sender, MouseButtonEventArgs e)
    {
        Value = Math.Min(Value + Step, Maximum);
        SyncText();
    }

    private void Down_Click(object sender, MouseButtonEventArgs e)
    {
        Value = Math.Max(Value - Step, Minimum);
        SyncText();
    }

    private void ValueBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Up)
        {
            Value = Math.Min(Value + Step, Maximum);
            SyncText();
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            Value = Math.Max(Value - Step, Minimum);
            SyncText();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            ApplyText();
            e.Handled = true;
        }
    }

    private void ValueBox_LostFocus(object sender, RoutedEventArgs e) => ApplyText();

    private void ApplyText()
    {
        if (_suppressUpdate) return;
        if (double.TryParse(ValueBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out double v))
        {
            Value = Math.Clamp(v, Minimum, Maximum);
        }
        SyncText();
    }
}
