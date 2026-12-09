using System;
using System.Collections.Generic;
using System.Linq;
using Screenbox.Core.Contexts;
using Screenbox.Core.MediaSources;
using Screenbox.Core.ViewModels;

namespace Screenbox.Core.Factories;

public sealed class MediaViewModelFactory
{
    private readonly IMediaSourceFactory _sourceFactory;
    private readonly LibraryContext _libraryContext;

    public MediaViewModelFactory(IMediaSourceFactory sourceFactory, LibraryContext libraryContext)
    {
        _sourceFactory = sourceFactory;
        _libraryContext = libraryContext;
    }

    /// <summary>
    /// Always creates a new <see cref="MediaViewModel"/> without any lookup.
    /// </summary>
    public MediaViewModel Create(IMediaSource source)
    {
        return new MediaViewModel(source);
    }

    /// <summary>
    /// Always creates a new <see cref="MediaViewModel"/> without any lookup.
    /// </summary>
    public MediaViewModel Create(Uri uri)
    {
        return new MediaViewModel(_sourceFactory.Create(uri));
    }

    /// <summary>
    /// Always creates a new <see cref="MediaViewModel"/> without any lookup.
    /// </summary>
    public MediaViewModel Create(string pathOrUri)
    {
        var vm = new MediaViewModel(_sourceFactory.Create(pathOrUri));
        if (vm.Source is IFileMediaSource fileSource && System.IO.File.Exists(fileSource.Path))
        {
            vm.DateAdded = System.IO.File.GetCreationTime(fileSource.Path);
        }

        return vm;
    }

    /// <summary>
    /// Returns an existing <see cref="MediaViewModel"/> from the current library state if found,
    /// otherwise creates a new one.
    /// </summary>
    public MediaViewModel GetOrCreate(string pathOrUri)
    {
        var existing = FindByLocation(_libraryContext.Music.Songs, pathOrUri)
                       ?? FindByLocation(_libraryContext.Videos.Videos, pathOrUri);
        return existing ?? Create(pathOrUri);
    }

    private static MediaViewModel? FindByLocation(IReadOnlyList<MediaViewModel> items, string location)
    {
        return items.FirstOrDefault(vm =>
            vm.Location.Equals(location, StringComparison.OrdinalIgnoreCase));
    }
}
