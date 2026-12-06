using System.Threading.Tasks;
using System.Windows;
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

    private readonly CheckBox _useMSR = new()
    {
        Content = Resource.ProcessorTDPAutomationStepControl_UseMSR,
        Margin = new(0, 4, 0, 0)
    };

    private readonly CheckBox _maintainTDP = new()
    {
        Content = Resource.ProcessorTDPAutomationStepControl_MaintainTDP,
        Margin = new(0, 4, 0, 0)
    };

    private readonly StackPanel _stackPanel = new() { HorizontalAlignment = HorizontalAlignment.Right };

    public ProcessorTDPAutomationStepControl(ProcessorTDPAutomationStep step) : base(step)
    {
        Icon = SymbolRegular.DeveloperBoardLightning20;
        Title = Resource.ProcessorTDPAutomationStepControl_Title;
        Subtitle = Resource.ProcessorTDPAutomationStepControl_Message;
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
            AddNumberBox(_stapm);

        AddNumberBox(_fast);
        AddNumberBox(_slow);

        if (_controller.SupportsMSR)
        {
            _useMSR.Checked += CheckBox_Changed;
            _useMSR.Unchecked += CheckBox_Changed;
            _stackPanel.Children.Add(_useMSR);
        }

        _maintainTDP.Checked += CheckBox_Changed;
        _maintainTDP.Unchecked += CheckBox_Changed;
        _stackPanel.Children.Add(_maintainTDP);

        AddNumberBox(_interval);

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

    private void AddNumberBox(NumberBox numberBox)
    {
        numberBox.TextChanged += (_, _) => RaiseChangedIfDifferent();
        _stackPanel.Children.Add(numberBox);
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

    private static NumberBox CreateNumberBox(string label, int maximum) => new()
    {
        Width = 200,
        Margin = new(0, 4, 0, 0),
        ClearButtonEnabled = false,
        MaxDecimalPlaces = 0,
        Minimum = 0,
        Maximum = maximum,
        SmallChange = 1,
        LargeChange = 5,
        PlaceholderText = label,
        ToolTip = label
    };
}
