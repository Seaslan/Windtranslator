using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Windtranslator;

// The built-in Reactor Image element converts string sources to URIs.
// Decoded previews need to bind ImageSource directly, without a placeholder URI.
public sealed record BitmapPreviewElement(ImageSource Source) : Element
{
    static BitmapPreviewElement()
    {
        var descriptor = new ControlDescriptor<BitmapPreviewElement, Image>
        {
            Factory = () => new Image { Stretch = Stretch.Uniform },
        }.OneWay(element => element.Source, (image, source) => image.Source = source);
        ControlRegistry.Register<BitmapPreviewElement, Image>(
            () => new DescriptorHandler<BitmapPreviewElement, Image>(descriptor));
    }
}
