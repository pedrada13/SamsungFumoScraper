namespace SamsungFumoScraper.Model;

public enum PresetModes
{
    AndroidPhone = 0,
    AndroidTabletWifi = 1,
    GalaxyBuds = 2,
    Advanced = 3
}

public static class PresetModeExtensions
{
    public static string ToDisplayName(this PresetModes mode) => mode switch
    {
        PresetModes.AndroidPhone => "Smartphone Android",
        PresetModes.AndroidTabletWifi => "Tablet Wi-Fi",
        PresetModes.GalaxyBuds => "Galaxy Buds",
        PresetModes.Advanced => "Modo Avançado (FotaAgent)",
        _ => mode.ToString()
    };
}