using Windows.Networking.Connectivity;

namespace Rise.Lyrics.Online;

internal static class NetworkStatus
{
    internal static bool HasInternetAccess()
    {
        var profile = NetworkInformation.GetInternetConnectionProfile();
        return profile?.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
    }
}
