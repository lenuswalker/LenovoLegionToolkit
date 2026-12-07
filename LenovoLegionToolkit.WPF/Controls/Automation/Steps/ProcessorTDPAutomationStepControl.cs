using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using LenovoLegionToolkit.Lib;
using LenovoLegionToolkit.Lib.Automation.Steps;
using LenovoLegionToolkit.Lib.Controllers.ProcessorTDP;
using LenovoLegionToolkit.WPF.Resources;
using Wpf.Ui.Common;
using NumberBox = Wpf.Ui.Controls.NumberBox;

namespace LenovoLegionToolkit.WPF.Controls.Automation.Steps;

public class ProcessorTDPAutomationStepControl : AbstractAutomationStepControl<ProcessorTDPAutomationStep>
{
    private const int MAXIMUM_WATTS = 250;
    private const int MAXIMUM_INTERVAL_SECONDS = 3600;

    private readonly ProcessorTDPController _controller = IoCContainer.Resolve<ProcessorTDPController>();

    private readonly NumberBox _stapm = CreateNumberBox(Resource.ProcessorTDPAutomationStepControl_Stapm, MAXIMUM_WATTS);
    private readonly NumberBox _fast = CreateNumberBox(Resource.ProcessorTDPAutomationStepControl_Fast, MAXIMUM_WATTS);
    private readonly NumberBox _slow = CreateNumberBox(Resource.ProcessorTDPAutomationStepControl_Slow, MAXIMUM_WATTS);
    private readonly NumberBox _interval = CreateNumberBox(Resource.ProcessorTDPAutomationStepControl_Interval, MAXIMUM_INTERVAL_SECONDS);

    private readonly CheckBox _useMSR = CreateCheckBox(Resource.ProcessorTDPAutomationStepControl_UseMSR);
    private readonly CheckBox _maintainTDP = CreateCheckBox(Resource.ProcessorTDPAutomationStepControl_MaintainTDP);

    private readonly StackPanel _stackPanel = new();

    public ProcessorTDPAutomationStepControl(ProcessorTDPAutomationStep step) : base(step)
    {
        Icon = SymbolRegular.DeveloperBoardLightning20;
        Title = Resource.ProcessorTDPAutomationStepControl_Title;
        Subtitle = Resource.ProcessorTDPAutomationStepControl_Message;
        TitleVerticalAlignment = VerticalAlignment.Bottom;
        SubtitleVerticalAlignment = VerticalAlignment.Top;
    }

    public override IAutomationStep CreateAutomationStep() => new ProcessorTDPAutomationStep(new ProcessorTDPState(
        _controller.SupportsStapm ? (int?)_stapm.Value ?? 0 : 0,
        (int?)_fast.Value ?? 0,
        (int?)_slow.Value ?? 0,
        _controller.SupportsMSR && _useMSR.IsChecked == true,
        _maintainTDP.IsChecked == true,
        (int?)_interval.Value ?? 0));

    protected override UIElement GetCustomControl()
    {
        if (_controller.SupportsStapm)
            AddNumberBox(_stapm, Resource.ProcessorTDPAutomationStepControl_Stapm);

        AddNumberBox(_fast, Resource.ProcessorTDPAutomationStepControl_Fast);
        AddNumberBox(_slow, Resource.ProcessorTDPAutomationStepControl_Slow);

        if (_controller.SupportsMSR)
            AddCheckBox(_useMSR);

        AddCheckBox(_maintainTDP);

        AddNumberBox(_interval, Resource.ProcessorTDPAutomationStepControl_Interval);

        return _stackPanel;
    }

    protected override void OnFinishedLoading() { }

    protected override Task RefreshAsync()
    {
        var state = AutomationStep.State;
        _stapm.Value = state.Stapm;
        _fast.Value = state.Fast;
        _slow.Value = state.Slow;
        _useMSR.IsChecked = state.UseMSR;
        _maintainTDP.IsChecked = state.MaintainTDP;
        _interval.Value = state.Interval;
        _interval.IsEnabled = state.MaintainTDP;
        return Task.CompletedTask;
    }

    private void AddNumberBox(NumberBox numberBox, string label)
    {
        numberBox.TextChanged += (_, _) => RaiseChangedIfDifferent();

        // The placeholder disappears once a value is entered, so keep the label next to the box.
        var textBlock = new TextBlock
        {
            Text = label,
            Margin = new(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        textBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new(0, 0, 0, 8)
        };
        row.Children.Add(textBlock);
        row.Children.Add(numberBox);

        _stackPanel.Children.Add(row);
    }

    private void AddCheckBox(CheckBox checkBox)
    {
        checkBox.Checked += CheckBox_Changed;
        checkBox.Unchecked += CheckBox_Changed;
        _stackPanel.Children.Add(checkBox);
    }

    private void CheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _interval.IsEnabled = _maintainTDP.IsChecked == true;
        RaiseChangedIfDifferent();
    }

    private void RaiseChangedIfDifferent()
    {
        if (!((ProcessorTDPAutomationStep)CreateAutomationStep()).State.Equals(AutomationStep.State))
            RaiseChanged();
    }

    private static NumberBox CreateNumberBox(string label, int maximum)
    {
        var numberBox = new NumberBox
        {
            Width = 150,
            ClearButtonEnabled = false,
            MaxDecimalPlaces = 0,
            Minimum = 0,
            Maximum = maximum,
            SmallChange = 1,
            LargeChange = 5
        };
        AutomationProperties.SetName(numberBox, label);
        return numberBox;
    }

    private static CheckBox CreateCheckBox(string label)
    {
        var checkBox = new CheckBox
        {
            Content = label,
            Margin = new(0, 0, 0, 8)
        };
        AutomationProperties.SetName(checkBox, label);
        return checkBox;
    }
}
