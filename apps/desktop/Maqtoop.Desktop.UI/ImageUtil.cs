using System.IO;
using System.Windows.Media.Imaging;
namespace Maqtoop.Desktop.UI;
public static class ImageUtil
{
    public static BitmapSource FromBytes(byte[] bytes)
    {
        if (bytes.Length is 0 or > 5242880) throw new ArgumentException("حجم الصورة غير صالح.");
        using var stream=new MemoryStream(bytes,false);
        var decoder=BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
        var frame=decoder.Frames[0];
        var width=frame.PixelWidth; var height=frame.PixelHeight;
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || (long)width * height > 16000000)
            throw new ArgumentException("أبعاد الصورة أكبر من المسموح.");
        var scale=Math.Min(1.0,Math.Min(1600.0 / width,1600.0 / height));
        stream.Position=0;
        var image=new BitmapImage(); image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad;
        // StreamSource has no URI cache key; IgnoreImageCache throws on WPF.
        image.DecodePixelWidth=Math.Max(1,(int)Math.Floor(width*scale));
        image.DecodePixelHeight=Math.Max(1,(int)Math.Floor(height*scale));
        image.StreamSource=stream; image.EndInit(); image.Freeze(); return image;
    }
}
