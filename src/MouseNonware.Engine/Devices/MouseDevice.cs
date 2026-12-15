using System.Globalization;

namespace MouseNonware.Engine.Devices;

/// <summary>Um mouse físico ligado ao PC, como o Windows o identifica.</summary>
/// <param name="Key">
/// Identidade estável do aparelho físico: o "contêiner" do Windows (o mesmo para todas as
/// interfaces de um mouse; dois mouses iguais em portas diferentes têm contêineres diferentes).
/// Sem contêiner, usa o caminho do dispositivo.
/// </param>
/// <param name="VendorId">Fabricante (VID) no padrão USB.</param>
/// <param name="ProductId">Produto (PID) no padrão USB.</param>
/// <param name="Name">Nome que o próprio mouse informa (pode faltar em alguns modelos).</param>
public sealed record MouseDevice(string Key, ushort VendorId, ushort ProductId, string? Name)
{
    /// <summary>"VID 361D · PID 0100", para mostrar na tela.</summary>
    public string HardwareText => VendorId == 0 && ProductId == 0
        ? "sem identificação USB"
        : $"VID {VendorId:X4} · PID {ProductId:X4}";

    /// <summary>Nome para mostrar: o informado pelo mouse ou, se faltar, a identificação USB.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"Mouse {HardwareText}" : Name!;

    /// <summary>
    /// Lê VID e PID do caminho do dispositivo, ex.: <c>\\?\HID#VID_361D&amp;PID_0100&amp;MI_00#...</c>.
    /// Mouses Bluetooth usam outro formato (<c>VID&amp;0002046d_PID&amp;b023</c> ou
    /// <c>VID&amp;02046d&amp;PID&amp;b023</c>: os dígitos a mais dizem a origem do número), também aceito.
    /// </summary>
    public static bool TryParseIds(string? path, out ushort vendorId, out ushort productId)
    {
        vendorId = 0;
        productId = 0;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        if ((TryReadHex(path, "VID_", out uint vid) && TryReadHex(path, "PID_", out uint pid))
            || (TryReadHex(path, "VID&", out vid) && TryReadHex(path, "PID&", out pid)))
        {
            vendorId = (ushort)(vid & 0xFFFF); // os 4 últimos dígitos são o número do fabricante
            productId = (ushort)(pid & 0xFFFF);
            return true;
        }

        return false;
    }

    /// <summary>Lê os dígitos hexadecimais logo depois do marcador (de 4 a 8).</summary>
    private static bool TryReadHex(string path, string marker, out uint value)
    {
        value = 0;
        int start = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return false;
        }

        start += marker.Length;
        int length = 0;
        while (start + length < path.Length && length < 8 && char.IsAsciiHexDigit(path[start + length]))
        {
            length++;
        }

        return length >= 4
            && uint.TryParse(path.AsSpan(start, length), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }
}
