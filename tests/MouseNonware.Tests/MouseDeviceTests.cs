using MouseNonware.Engine.Devices;

namespace MouseNonware.Tests;

public class MouseDeviceTests
{
    [Theory]
    [InlineData(@"\\?\HID#VID_361D&PID_0100&MI_00#8&2f9f1c&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}", 0x361D, 0x0100)]
    [InlineData(@"\\?\hid#vid_046d&pid_c547&mi_02&col01#9&abc&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}", 0x046D, 0xC547)]
    [InlineData(@"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0002046d_PID&b023&Col01#9&1&0&0000#{378de44c}", 0x046D, 0xB023)]
    [InlineData(@"\\?\HID#{00001812-0000-1000-8000-00805f9b34fb}&Dev&VID&02046d&PID&b023&REV&0007_d1c2#9&1#{378de44c}", 0x046D, 0xB023)]
    public void Reads_vendor_and_product_from_the_device_path(string path, int vendor, int product)
    {
        Assert.True(MouseDevice.TryParseIds(path, out ushort vid, out ushort pid));
        Assert.Equal(vendor, vid);
        Assert.Equal(product, pid);
    }

    [Theory]
    [InlineData(@"\\?\Root#RDP_MOU#0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}")]
    [InlineData(@"\\?\HID#VID_ZZZZ&PID_0100")]
    [InlineData("")]
    [InlineData(null)]
    public void Paths_without_usb_ids_are_rejected(string? path)
    {
        Assert.False(MouseDevice.TryParseIds(path, out ushort vid, out ushort pid));
        Assert.Equal(0, vid);
        Assert.Equal(0, pid);
    }

    [Fact]
    public void Display_name_falls_back_to_the_usb_ids()
    {
        Assert.Equal("ULX", new MouseDevice("k", 0x361D, 0x0100, "ULX").DisplayName);
        Assert.Equal("Mouse VID 361D · PID 0100", new MouseDevice("k", 0x361D, 0x0100, null).DisplayName);
        Assert.Equal("Mouse sem identificação USB", new MouseDevice("k", 0, 0, " ").DisplayName);
    }
}
