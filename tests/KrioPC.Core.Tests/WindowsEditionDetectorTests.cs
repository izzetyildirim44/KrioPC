using KrioPC.Core.Services;

namespace KrioPC.Core.Tests;

public sealed class WindowsEditionDetectorTests
{
    [Theory]
    [InlineData("Windows 11 Pro Education", "ProEducation", false, ProtectionEngineType.SmartShield)]
    [InlineData("Windows 10 Education", "Education", true, ProtectionEngineType.Uwf)]
    [InlineData("Windows 11 Enterprise", "Enterprise", true, ProtectionEngineType.Uwf)]
    [InlineData("Windows 10 Enterprise LTSC 2021", "EnterpriseS", true, ProtectionEngineType.Uwf)]
    [InlineData("Windows 11 IoT Enterprise", "IoTEnterprise", true, ProtectionEngineType.Uwf)]
    [InlineData("Windows 11 Pro", "Professional", false, ProtectionEngineType.SmartShield)]
    [InlineData("Windows 10 Home", "Core", false, ProtectionEngineType.SmartShield)]
    public void Evaluate_WindowsSurumuneGoreDogruMotoruSecmeli(
        string productName,
        string editionId,
        bool expectedUwf,
        ProtectionEngineType expectedEngine)
    {
        WindowsEditionInfo info = WindowsEditionDetector.Evaluate(productName, editionId);

        Assert.Equal(expectedUwf, info.SupportsUwf);
        Assert.Equal(expectedEngine, info.RecommendedEngine);
    }
}
