using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

internal static class BrandAssets
{
    // Render the sidebar vector at each native icon size. The application uses
    // the copies in App/Assets, so a normal build never needs to run Tests.
    public static void Export(Control logo, string output)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        using var ico = new BinaryWriter(File.Create(Path.Combine(output, "Assistant.ico")));
        ico.Write((ushort)0);
        ico.Write((ushort)1);
        ico.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        var images = new List<byte[]>();
        foreach (var size in sizes)
        {
            double dpi = 96 * size / logo.Bounds.Width;
            using var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(dpi, dpi));
            bitmap.Render(logo);
            using var png = new MemoryStream();
            bitmap.Save(png, PngBitmapEncoderOptions.Default);
            images.Add(png.ToArray());
            ico.Write((byte)(size % 256));
            ico.Write((byte)(size % 256));
            ico.Write((ushort)0);
            ico.Write((ushort)1);
            ico.Write((ushort)32);
            ico.Write((int)png.Length);
            ico.Write(offset);
            offset += (int)png.Length;
        }
        foreach (var bytes in images) ico.Write(bytes);
        File.WriteAllBytes(Path.Combine(output, "assistant-icon.png"), images[^1]);
    }
}
