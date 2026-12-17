using Fx3uMonitor.Communication;
using Fx3uMonitor.Vision;

namespace Fx3uMonitor.Tests;

public sealed class VisionTests
{
    [Theory]
    [InlineData("https://teachablemachine.withgoogle.com/models/xKl93K4Nm/", "https://teachablemachine.withgoogle.com/models/xKl93K4Nm/")]
    [InlineData("https://teachablemachine.withgoogle.com/models/xKl93K4Nm", "https://teachablemachine.withgoogle.com/models/xKl93K4Nm/")]
    [InlineData("https://teachablemachine.withgoogle.com/models/xKl93K4Nm/model.json", "https://teachablemachine.withgoogle.com/models/xKl93K4Nm/")]
    [InlineData("https://teachablemachine.withgoogle.com/models/xKl93K4Nm/metadata.json", "https://teachablemachine.withgoogle.com/models/xKl93K4Nm/")]
    [InlineData("xKl93K4Nm", "https://teachablemachine.withgoogle.com/models/xKl93K4Nm/")]
    public void NormalizeModelUrl_ValidInputs_ReturnsNormalizedBaseUrl(string input, string expected)
    {
        string normalized = TeachableMachineUrlHelper.NormalizeModelUrl(input);

        Assert.Equal(expected, normalized);
        Assert.Equal(expected + "model.json", TeachableMachineUrlHelper.GetModelJsonUrl(input));
        Assert.Equal(expected + "metadata.json", TeachableMachineUrlHelper.GetMetadataJsonUrl(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ftp://teachablemachine.withgoogle.com/models/xKl93K4Nm/")]
    [InlineData("invalid model id")]
    public void NormalizeModelUrl_InvalidInputs_ThrowsArgumentException(string? input)
    {
        Assert.Throws<ArgumentException>(() => TeachableMachineUrlHelper.NormalizeModelUrl(input));
    }

    [Fact]
    public void FormatYPointName_MapsOctalAddressesCorrectly()
    {
        Assert.Equal("Y0", VisionPlcCoordinator.FormatYPointName(0));
        Assert.Equal("Y7", VisionPlcCoordinator.FormatYPointName(7));
        Assert.Equal("Y10", VisionPlcCoordinator.FormatYPointName(8));
        Assert.Equal("Y17", VisionPlcCoordinator.FormatYPointName(15));
    }

    [Fact]
    public void EvaluateAndApply_RequiresConsecutiveFramesForWebcam_AndRespectsThreshold()
    {
        using var mock = new MockFx3uClient();
        mock.Connect("MOCK");

        var coordinator = new VisionPlcCoordinator(mock)
        {
            ConfidenceThreshold = 0.80,
            RequiredConsecutiveFrames = 3,
            IsPlcLinkEnabled = true
        };
        coordinator.SetLabels(["111", "222", "000"]);
        coordinator.SetRuleMapping("111", 0);
        coordinator.SetRuleMapping("222", 1);

        var lowConfidence = MakeResult("webcam", ("111", 0.65), ("222", 0.25), ("000", 0.10));
        VisionEvaluationOutcome lowOutcome = coordinator.EvaluateAndApply(lowConfidence);
        Assert.False(lowOutcome.MeetsThreshold);
        Assert.False(lowOutcome.IsStable);
        Assert.False(mock.ReadY0ToY17()[0]);

        var high111 = MakeResult("webcam", ("111", 0.92), ("222", 0.05), ("000", 0.03));
        Assert.False(coordinator.EvaluateAndApply(high111).IsStable);
        Assert.False(mock.ReadY0ToY17()[0]);

        Assert.False(coordinator.EvaluateAndApply(high111).IsStable);
        Assert.False(mock.ReadY0ToY17()[0]);

        VisionEvaluationOutcome stableOutcome = coordinator.EvaluateAndApply(high111);
        Assert.True(stableOutcome.IsStable);
        Assert.True(stableOutcome.PlcApplied);
        Assert.Equal("111", stableOutcome.TriggeredLabel);
        Assert.Equal(0, stableOutcome.TriggeredYIndex);
        Assert.True(mock.ReadY0ToY17()[0]);
    }

    [Fact]
    public void EvaluateAndApply_ExclusiveMode_SwitchesOutputsAndClearsOnUnmappedLabel()
    {
        using var mock = new MockFx3uClient();
        mock.Connect("MOCK");

        var coordinator = new VisionPlcCoordinator(mock)
        {
            ConfidenceThreshold = 0.80,
            RequiredConsecutiveFrames = 3,
            IsPlcLinkEnabled = true,
            ExclusiveOutputMode = true
        };
        coordinator.SetLabels(["111", "222", "000"]);
        coordinator.SetRuleMapping("111", 0);
        coordinator.SetRuleMapping("222", 1);

        // 單張圖片模式不需等待多幀
        coordinator.EvaluateAndApply(MakeResult("image", ("111", 0.95)), isSingleImage: true);
        bool[] yAfter111 = mock.ReadY0ToY17();
        Assert.True(yAfter111[0]);
        Assert.False(yAfter111[1]);

        coordinator.EvaluateAndApply(MakeResult("image", ("222", 0.91)), isSingleImage: true);
        bool[] yAfter222 = mock.ReadY0ToY17();
        Assert.False(yAfter222[0]);
        Assert.True(yAfter222[1]);

        // "000" 未綁定輸出接點：互斥模式下應清除其他已綁定 Y 輸出
        coordinator.EvaluateAndApply(MakeResult("image", ("000", 0.88)), isSingleImage: true);
        bool[] yAfter000 = mock.ReadY0ToY17();
        Assert.False(yAfter000[0]);
        Assert.False(yAfter000[1]);
    }

    [Fact]
    public void EvaluateAndApply_WhenPlcLinkDisabled_DoesNotWriteOutputs()
    {
        using var mock = new MockFx3uClient();
        mock.Connect("MOCK");

        var coordinator = new VisionPlcCoordinator(mock)
        {
            ConfidenceThreshold = 0.70,
            IsPlcLinkEnabled = false
        };
        coordinator.SetLabels(["111", "222", "000"], assignDefaultOutputs: true);

        VisionEvaluationOutcome outcome = coordinator.EvaluateAndApply(
            MakeResult("image", ("111", 0.99)),
            isSingleImage: true);

        Assert.True(outcome.IsStable);
        Assert.False(outcome.PlcApplied);
        Assert.All(mock.ReadY0ToY17(), state => Assert.False(state));
    }

    [Fact]
    public void SetLabels_PreservesExistingMappingsWhenReloaded()
    {
        using var mock = new MockFx3uClient();
        var coordinator = new VisionPlcCoordinator(mock);
        coordinator.SetLabels(["111", "222", "000"]);
        coordinator.SetRuleMapping("222", 5);

        coordinator.SetLabels(["000", "222", "333"]);
        var rules = coordinator.GetRules().ToDictionary(r => r.Label, r => r.YPointIndex);

        Assert.Null(rules["000"]);
        Assert.Equal(5, rules["222"]);
        Assert.Null(rules["333"]);
    }

    [Fact]
    public void BuiltInLampRules_111Yellow222Silver000Null_ControlYellowAndRedLamps()
    {
        using var mock = new MockFx3uClient();
        mock.Connect("MOCK");

        var coordinator = new VisionPlcCoordinator(mock)
        {
            ConfidenceThreshold = 0.80,
            IsPlcLinkEnabled = true,
            ExclusiveOutputMode = true
        };
        coordinator.SetLabels(["111", "222", "000"]);

        // 111 -> 亮黃燈 (Y16 = index 14), 紅燈 (Y15 = index 13) 滅
        coordinator.EvaluateAndApply(MakeResult("image", ("111", 0.95)), isSingleImage: true);
        bool[] y111 = mock.ReadY0ToY17();
        Assert.True(y111[14]);
        Assert.False(y111[13]);

        // 222 -> 亮紅燈 (Y15 = index 13), 黃燈 (Y16 = index 14) 滅
        coordinator.EvaluateAndApply(MakeResult("image", ("222", 0.93)), isSingleImage: true);
        bool[] y222 = mock.ReadY0ToY17();
        Assert.False(y222[14]);
        Assert.True(y222[13]);

        // 000 -> 不亮燈 (Y15 與 Y16 皆滅)
        coordinator.EvaluateAndApply(MakeResult("image", ("000", 0.90)), isSingleImage: true);
        bool[] y000 = mock.ReadY0ToY17();
        Assert.False(y000[14]);
        Assert.False(y000[13]);
    }

    [Fact]
    public void BuiltInLampRules_YellowSilverNull_AlsoWorkCaseInsensitively()
    {
        using var mock = new MockFx3uClient();
        mock.Connect("MOCK");

        var coordinator = new VisionPlcCoordinator(mock)
        {
            ConfidenceThreshold = 0.80,
            IsPlcLinkEnabled = true,
            ExclusiveOutputMode = true
        };
        coordinator.SetLabels(["Yellow", "Silver", "NULL"]);

        coordinator.EvaluateAndApply(MakeResult("image", ("yellow", 0.91)), isSingleImage: true);
        Assert.True(mock.ReadY0ToY17()[14]);
        Assert.False(mock.ReadY0ToY17()[13]);

        coordinator.EvaluateAndApply(MakeResult("image", ("SILVER", 0.91)), isSingleImage: true);
        Assert.False(mock.ReadY0ToY17()[14]);
        Assert.True(mock.ReadY0ToY17()[13]);

        coordinator.EvaluateAndApply(MakeResult("image", ("null", 0.91)), isSingleImage: true);
        Assert.False(mock.ReadY0ToY17()[14]);
        Assert.False(mock.ReadY0ToY17()[13]);
    }

    [Fact]
    public void FeedingChuteManager_AddFeedAndCapacity_WorksCorrectly()
    {
        using var virtualPlc = new MockFx3uClient();
        virtualPlc.Connect("VIRTUAL");
        var chute = new FeedingChuteManager(maxCapacity: 2);

        Assert.True(chute.TryAddFromVisionLabel("111", out var item1, out _));
        Assert.Equal(FeedingWorkpieceKind.Yellow, item1!.Kind);

        Assert.True(chute.TryAddFromVisionLabel("222", out var item2, out _));
        Assert.Equal(FeedingWorkpieceKind.Silver, item2!.Kind);

        // 000 不可加入入料槽
        Assert.False(chute.TryAddFromVisionLabel("000", out _, out _));
        // 已滿不可再加入
        Assert.False(chute.TryAddWorkpiece(FeedingWorkpieceKind.Yellow, "手動", out _, out _));
        Assert.Equal(2, chute.Count);

        // 依序進料
        Assert.True(chute.TryFeedNext(virtualPlc, out var fed1, out _));
        Assert.Equal(FeedingWorkpieceKind.Yellow, fed1!.Kind);
        Assert.Equal(1, chute.Count);

        chute.Clear();
        Assert.True(chute.IsEmpty);
    }

    [Fact]
    public void VirtualPhysicalTwinClient_MirrorsOutputsWhenTwinSyncEnabled()
    {
        using var primary = new MockFx3uClient();
        using var twin = new MockFx3uClient();
        using var syncClient = new VirtualPhysicalTwinClient(primary, twin);

        syncClient.Connect("COM3");
        syncClient.IsTwinSyncEnabled = true;
        syncClient.ForceY(14, true); // Y16 黃燈

        Assert.True(primary.ReadY0ToY17()[14]);
        Assert.True(twin.ReadY0ToY17()[14]);

        syncClient.IsTwinSyncEnabled = false;
        syncClient.ForceY(14, false);
        Assert.False(primary.ReadY0ToY17()[14]);
        Assert.True(twin.ReadY0ToY17()[14]); // 關閉虛實同動時不同步
    }

    private static VisionInferenceResult MakeResult(string source, params (string Label, double Prob)[] items)
    {
        var list = items.Select(i => new VisionPredictionItem(i.Label, i.Prob)).ToList();
        return new VisionInferenceResult(DateTimeOffset.UtcNow, source, list);
    }
}
