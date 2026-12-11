using HardwareBenchmark.Application.Localization;

namespace HardwareBenchmark.UnitTests;

/// <summary>Sensor names: translated by id when every platform uses that id, otherwise the platform's own name.</summary>
public sealed class SensorNameTests
{
    [Theory]
    [InlineData("cpu.usage", "CPU usage", "Uso da CPU")]
    [InlineData("cpu.core3.usage", "CPU 3 usage", "Uso da CPU 3")]
    [InlineData("cpu.core12.frequency", "CPU 12 frequency (effective)", "Frequência da CPU 12")]
    [InlineData("cpu.power.package-0", "CPU package power (package-0)", "Potência do pacote da CPU (package-0)")]
    [InlineData("gpu.0.temperature", "GPU temperature", "Temperatura da GPU")]
    [InlineData("battery.BAT0.charge", "Battery charge (BAT0)", "Carga da bateria (BAT0)")]
    [InlineData("battery.charge", "Battery charge", "Carga da bateria")]
    [InlineData("memory.load", "Memory load", "Carga de memória")]
    [InlineData("hwmon.nvme0.temp1", "nvme: Composite", "nvme: Composite")]
    [InlineData("disk.vda.read", "vda read", "vda read")]
    [InlineData("gpu.0.temp2", "GPU junction temperature", "GPU junction temperature")]
    public void SensorName_TranslatesKnownIds_AndKeepsPlatformNames(string id, string platformName, string portuguese)
    {
        Assert.Equal(portuguese, Localizer.For(Localizer.Portuguese).SensorName(id, platformName));
        Assert.Equal(platformName, Localizer.For(Localizer.English).SensorName(id, platformName));
    }
}
