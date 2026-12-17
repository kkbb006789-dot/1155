using Fx3uMonitor.Communication;

namespace Fx3uMonitor.Vision;

/// <summary>
/// 負責管理 Teachable Machine 辨識結果的信心門檻、連續幀穩定防抖與 FX3U Y 接點連動輸出。
/// </summary>
public sealed class VisionPlcCoordinator
{
    private readonly IFx3uClient _client;
    private readonly object _syncLock = new();
    private readonly List<VisionPlcRule> _rules = [];
    private readonly Dictionary<int, bool> _lastWrittenYStates = [];

    private double _confidenceThreshold = 0.80;
    private int _requiredConsecutiveFrames = 3;
    private bool _isPlcLinkEnabled;
    private bool _exclusiveOutputMode = true;

    private string? _candidateLabel;
    private int _candidateStreak;
    private string? _activeTriggeredLabel;

    public VisionPlcCoordinator(IFx3uClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public double ConfidenceThreshold
    {
        get { lock (_syncLock) return _confidenceThreshold; }
        set
        {
            if (value is < 0.05 or > 1.0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "信心門檻必須介於 0.05 到 1.0 之間。");
            }

            lock (_syncLock)
            {
                _confidenceThreshold = value;
            }
        }
    }

    public int RequiredConsecutiveFrames
    {
        get { lock (_syncLock) return _requiredConsecutiveFrames; }
        set
        {
            if (value < 1 || value > 30)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "穩定幀數必須介於 1 到 30 之間。");
            }

            lock (_syncLock)
            {
                _requiredConsecutiveFrames = value;
            }
        }
    }

    public bool IsPlcLinkEnabled
    {
        get { lock (_syncLock) return _isPlcLinkEnabled; }
        set
        {
            lock (_syncLock)
            {
                _isPlcLinkEnabled = value;
                if (!value)
                {
                    _lastWrittenYStates.Clear();
                    _activeTriggeredLabel = null;
                }
            }
        }
    }

    public bool ExclusiveOutputMode
    {
        get { lock (_syncLock) return _exclusiveOutputMode; }
        set { lock (_syncLock) _exclusiveOutputMode = value; }
    }

    public IReadOnlyList<VisionPlcRule> GetRules()
    {
        lock (_syncLock)
        {
            return _rules.Select(r => new VisionPlcRule(r.Label, r.YPointIndex)).ToList();
        }
    }

    /// <summary>
    /// 依據模型標籤重建規則清單，並保留同名標籤原有的 Y 接點設定。
    /// 內建支援 Google Teachable Machine 預設燈號對應：
    /// Yellow -> Y16 (黃燈)、Silver -> Y15 (紅燈)、NULL -> 不亮燈。
    /// </summary>
    public void SetLabels(IEnumerable<string> labels, bool assignDefaultOutputs = false)
    {
        ArgumentNullException.ThrowIfNull(labels);

        lock (_syncLock)
        {
            var existing = _rules.ToDictionary(r => r.Label, r => r.YPointIndex, StringComparer.OrdinalIgnoreCase);
            _rules.Clear();

            int nextAutoY = 0;
            foreach (string rawLabel in labels)
            {
                string label = rawLabel?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(label) || _rules.Any(r => string.Equals(r.Label, label, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                int? mappedY = existing.TryGetValue(label, out int? prevY) ? prevY : GetBuiltInDefaultYPoint(label);
                if (mappedY is null && assignDefaultOutputs && !IsNullClassLabel(label) && nextAutoY < Fx3uSerialClient.PointCount)
                {
                    mappedY = nextAutoY++;
                }

                _rules.Add(new VisionPlcRule(label, mappedY));
            }

            ResetStabilityStateUnsafe();
        }
    }

    /// <summary>
    /// 取得內建標籤預設對應的 FX3U Y 接點：
    /// 111 / Yellow -> Y16 (索引 14，黃燈)、222 / Silver -> Y15 (索引 13，紅燈)、000 / NULL -> null (不亮燈)。
    /// </summary>
    public static int? GetBuiltInDefaultYPoint(string label)
    {
        if (string.Equals(label, "111", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(label, "Yellow", StringComparison.OrdinalIgnoreCase))
        {
            return 14; // Y16: YL 黃燈
        }

        if (string.Equals(label, "222", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(label, "Silver", StringComparison.OrdinalIgnoreCase))
        {
            return 13; // Y15: RL 紅燈
        }

        if (IsNullClassLabel(label))
        {
            return null; // 000 / NULL: 不亮燈
        }

        return null;
    }

    private static bool IsNullClassLabel(string label) =>
        string.Equals(label, "000", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(label, "NULL", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(label, "None", StringComparison.OrdinalIgnoreCase);

    public void SetRuleMapping(string label, int? yPointIndex)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            throw new ArgumentException("標籤名稱不可為空白。", nameof(label));
        }

        if (yPointIndex is < 0 or >= Fx3uSerialClient.PointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(yPointIndex), "Y 接點索引必須介於 0 到 15 之間。");
        }

        lock (_syncLock)
        {
            VisionPlcRule? existing = _rules.FirstOrDefault(r => string.Equals(r.Label, label, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                _rules.Add(new VisionPlcRule(label, yPointIndex));
            }
            else
            {
                existing.YPointIndex = yPointIndex;
            }

            _lastWrittenYStates.Clear();
        }
    }

    public void ResetStabilityState()
    {
        lock (_syncLock)
        {
            ResetStabilityStateUnsafe();
        }
    }

    /// <summary>
    /// 評估單次視覺推論結果，並在符合門檻與穩定條件時更新 FX3U Y 接點輸出。
    /// </summary>
    public VisionEvaluationOutcome EvaluateAndApply(VisionInferenceResult result, bool isSingleImage = false)
    {
        ArgumentNullException.ThrowIfNull(result);

        lock (_syncLock)
        {
            VisionPredictionItem? top = result.TopPrediction;
            if (top is null)
            {
                ResetStabilityStateUnsafe();
                return new VisionEvaluationOutcome(
                    null, 0, false, false, null, null, false, "尚無有效辨識結果。");
            }

            bool meetsThreshold = top.Probability >= _confidenceThreshold;
            if (!meetsThreshold)
            {
                _candidateLabel = null;
                _candidateStreak = 0;
                return new VisionEvaluationOutcome(
                    top.ClassName,
                    top.Probability,
                    false,
                    false,
                    _activeTriggeredLabel,
                    null,
                    false,
                    $"最高類別 {top.ClassName} ({top.Probability:P1}) 低於門檻 {_confidenceThreshold:P0}");
            }

            if (isSingleImage)
            {
                _candidateLabel = top.ClassName;
                _candidateStreak = _requiredConsecutiveFrames;
            }
            else
            {
                if (string.Equals(_candidateLabel, top.ClassName, StringComparison.OrdinalIgnoreCase))
                {
                    _candidateStreak++;
                }
                else
                {
                    _candidateLabel = top.ClassName;
                    _candidateStreak = 1;
                }
            }

            bool isStable = _candidateStreak >= _requiredConsecutiveFrames;
            if (!isStable)
            {
                return new VisionEvaluationOutcome(
                    top.ClassName,
                    top.Probability,
                    true,
                    false,
                    _activeTriggeredLabel,
                    null,
                    false,
                    $"偵測到 {top.ClassName} ({top.Probability:P1})，穩定確認中 ({_candidateStreak}/{_requiredConsecutiveFrames})");
            }

            VisionPlcRule? rule = _rules.FirstOrDefault(r => string.Equals(r.Label, top.ClassName, StringComparison.OrdinalIgnoreCase));
            int? targetY = rule is not null ? rule.YPointIndex : GetBuiltInDefaultYPoint(top.ClassName);
            _activeTriggeredLabel = top.ClassName;

            if (!_isPlcLinkEnabled)
            {
                string yDesc = targetY.HasValue ? FormatYPointName(targetY.Value) : "無對應輸出";
                return new VisionEvaluationOutcome(
                    top.ClassName,
                    top.Probability,
                    true,
                    true,
                    top.ClassName,
                    targetY,
                    false,
                    $"已穩定辨識：{top.ClassName} ({top.Probability:P1}) [{yDesc}，PLC 連動未啟用]");
            }

            if (!_client.IsConnected)
            {
                return new VisionEvaluationOutcome(
                    top.ClassName,
                    top.Probability,
                    true,
                    true,
                    top.ClassName,
                    targetY,
                    false,
                    $"已穩定辨識：{top.ClassName} ({top.Probability:P1})，但 PLC 尚未連線");
            }

            bool wroteAny = ApplyPlcOutputsUnsafe(targetY);
            string appliedDesc = targetY.HasValue
                ? $"已輸出 {FormatYPointName(targetY.Value)}=ON"
                : "已清除連動 Y 輸出 (無綁定接點)";

            return new VisionEvaluationOutcome(
                top.ClassName,
                top.Probability,
                true,
                true,
                top.ClassName,
                targetY,
                wroteAny,
                $"已穩定辨識：{top.ClassName} ({top.Probability:P1}) → {appliedDesc}");
        }
    }

    public static string FormatYPointName(int index)
    {
        if (index is < 0 or >= Fx3uSerialClient.PointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        return index < 8 ? $"Y{index}" : $"Y{index + 2}";
    }

    private bool ApplyPlcOutputsUnsafe(int? targetY)
    {
        bool wroteAny = false;

        if (_exclusiveOutputMode)
        {
            var mappedPoints = _rules
                .Where(r => r.YPointIndex.HasValue)
                .Select(r => r.YPointIndex!.Value)
                .Distinct()
                .ToList();

            foreach (int yIndex in mappedPoints)
            {
                if (targetY.HasValue && yIndex == targetY.Value)
                {
                    continue;
                }

                if (!_lastWrittenYStates.TryGetValue(yIndex, out bool prev) || prev)
                {
                    _client.ForceY(yIndex, false);
                    _lastWrittenYStates[yIndex] = false;
                    wroteAny = true;
                }
            }
        }

        if (targetY.HasValue)
        {
            int yIndex = targetY.Value;
            if (!_lastWrittenYStates.TryGetValue(yIndex, out bool prev) || !prev)
            {
                _client.ForceY(yIndex, true);
                _lastWrittenYStates[yIndex] = true;
                wroteAny = true;
            }
        }

        return wroteAny;
    }

    private void ResetStabilityStateUnsafe()
    {
        _candidateLabel = null;
        _candidateStreak = 0;
        _activeTriggeredLabel = null;
        _lastWrittenYStates.Clear();
    }
}
