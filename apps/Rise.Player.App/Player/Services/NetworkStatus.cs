using Windows.Networking.Connectivity;

namespace Rise.App.Player.Services;

// Checks whether the machine has working internet access, so online lookups can be skipped when offline.
internal static class NetworkStatus
{
    internal static bool HasInternetAccess()
    {
        var profile = NetworkInformation.GetInternetConnectionProfile();
        return profile?.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;
    }
}
