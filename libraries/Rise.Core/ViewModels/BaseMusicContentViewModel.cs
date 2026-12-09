using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Screenbox.Core.ViewModels;

public abstract partial class BaseMusicContentViewModel : ObservableRecipient
{
    [ObservableProperty]
    public partial IReadOnlyList<MediaViewModel> Songs { get; set; } = Array.Empty<MediaViewModel>();

    [ObservableProperty] public partial bool IsLoading { get; set; }
}
