using System;
using System.Threading;
using System.Threading.Tasks;

namespace Rise.Amm;

public sealed record ConvertProfile(
    string Name,
    string Extension,
    string ContainerFormat,
    string VideoCodec,
    string AudioCodec,
    bool IsVideoOutput,
    bool IsLossless);

public sealed record MediaConvertRequest(
    string SourcePath,
    string DestinationPath,
    ConvertProfile Profile,
    int QualityPercent,
    bool Deinterlace);

public interface IMediaConverter
{
    Task ConvertAsync(MediaConvertRequest request, IProgress<double> progress, CancellationToken cancellationToken);
}
