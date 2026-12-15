using CommunityToolkit.Mvvm.ComponentModel;
using MouseNonware.Engine.Devices;

namespace MouseNonware.App.ViewModels;

/// <summary>Um mouse ligado, na lista "Mouses ligados" do diagnóstico.</summary>
public sealed partial class MouseDeviceRow(MouseDevice device) : ObservableObject
{
    public MouseDevice Device { get; } = device;

    public string Name => Device.DisplayName;

    public string HardwareText => Device.HardwareText;

    /// <summary>É o mouse que se mexeu por último.</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }
}
