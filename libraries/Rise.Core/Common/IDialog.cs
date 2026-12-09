using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;

namespace Screenbox.Core.Common;

public interface IDialog
{
    object Title { get; set; }
    ContentDialogButton DefaultButton { get; set; }
    Task<ContentDialogResult> ShowAsync();
}
