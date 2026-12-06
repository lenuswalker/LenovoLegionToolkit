namespace LenovoLegionToolkit.Lib.Settings;

public class RazerKeyboardSettings() : AbstractSettings<RazerKeyboardSettings.RazerKeyboardSettingsStore>("razer_keyboard.json")
{
    public class RazerKeyboardSettingsStore
    {
        /// <summary>False until the backlight is first changed here, so lighting set elsewhere is left alone until then.</summary>
        public bool IsEnabled { get; set; }
        public RazerKeyboardBacklightState AC { get; set; }
        public RazerKeyboardBacklightState Battery { get; set; }
    }

    protected override RazerKeyboardSettingsStore Default => new()
    {
        IsEnabled = false,
        AC = RazerKeyboardBacklightState.Default,
        Battery = new(RazerKeyboardBacklightEffect.Static, RGBColor.Green, 50, 30),
    };
}
