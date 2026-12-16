using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Rise.App.Player;

// One mpv plugin file. Raises RemoveRequested so the hosting page can confirm before deleting it.
public sealed partial class MpvPluginCard : UserControl
{
    public MpvPluginCard(string path)
    {
        InitializeComponent();
        Path = path;
    }

    public string Path { get; }

    public string FileName => System.IO.Path.GetFileName(Path);

    public event EventHandler<string>? RemoveRequested;

    private void OnRemoveClick(object sender, RoutedEventArgs e) => RemoveRequested?.Invoke(this, Path);
}
