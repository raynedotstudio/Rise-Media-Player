using System;
using System.Collections.Generic;
using Rise.App.Player;
using Rise.Lyrics;

namespace Rise.App.Player.Extensions;

// Exposes the host's lyrics state to the lyrics extension's view without giving it the whole view model.
internal sealed class LyricsHostAdapter : ILyricsHost
{
    private readonly PlayerViewModel viewModel;

    public LyricsHostAdapter(PlayerViewModel viewModel)
    {
        this.viewModel = viewModel;
        viewModel.LyricsChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        viewModel.ActiveLyricLineChanged += (_, line) => ActiveLineChanged?.Invoke(this, line);
    }

    public IReadOnlyList<LyricLine> DisplayLines => viewModel.DisplayLyricsLines;

    public bool IsLoading => viewModel.IsLoadingLyrics;

    public LyricLine? ActiveLine => viewModel.ActiveLyricLine;

    public bool HasMedia => viewModel.HasMedia;

    public string Source => viewModel.LyricsSource;

    public string VideoId => viewModel.LyricsVideoId;

    public string Submitter => viewModel.LyricsSubmitter;

    public string SubmitterKeyId => viewModel.LyricsSubmitterKeyId;

    public long PositionMs => viewModel.CurrentPositionMs;

    public void SyncPosition() => viewModel.SyncLyrics();

    public void Seek(long positionMs) => viewModel.Seek(positionMs);

    public event EventHandler? Changed;

    public event EventHandler<LyricLine?>? ActiveLineChanged;
}
