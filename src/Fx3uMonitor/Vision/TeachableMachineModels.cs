namespace Fx3uMonitor.Vision;

/// <summary>
/// Google Teachable Machine 影像分類模型相關常數與網址正規化工具。
/// </summary>
public static class TeachableMachineUrlHelper
{
    public const string DefaultModelUrl = "https://teachablemachine.withgoogle.com/models/xKl93K4Nm/";
    private const string TeachableMachineModelsPrefix = "https://teachablemachine.withgoogle.com/models/";

    /// <summary>
    /// 將使用者輸入的模型網址或模型 ID 正規化為以斜線結尾的基底 URL。
    /// 支援完整網址（含或不含結尾斜線、model.json、metadata.json）或單純模型代碼（例如 xKl93K4Nm）。
    /// </summary>
    public static string NormalizeModelUrl(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("請輸入 Google Teachable Machine 模型網址或模型代碼。", nameof(input));
        }

        string trimmed = input.Trim();

        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            // 若使用者只輸入模型代碼（如 xKl93K4Nm），自動補全 Teachable Machine 網址
            if (trimmed.Contains(' ') || trimmed.Contains('/') || trimmed.Contains('\\'))
            {
                throw new ArgumentException("模型網址格式不正確，請輸入有效的 http/https 網址或模型代碼。", nameof(input));
            }

            return $"{TeachableMachineModelsPrefix}{trimmed}/";
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("模型網址必須為有效的 http 或 https URL。", nameof(input));
        }

        string absolute = uri.GetLeftPart(UriPartial.Path);
        if (absolute.EndsWith("/model.json", StringComparison.OrdinalIgnoreCase))
        {
            absolute = absolute[..^"model.json".Length];
        }
        else if (absolute.EndsWith("/metadata.json", StringComparison.OrdinalIgnoreCase))
        {
            absolute = absolute[..^"metadata.json".Length];
        }

        if (!absolute.EndsWith('/'))
        {
            absolute += "/";
        }

        return absolute;
    }

    public static string GetModelJsonUrl(string normalizedBaseUrl)
    {
        string baseUrl = NormalizeModelUrl(normalizedBaseUrl);
        return $"{baseUrl}model.json";
    }

    public static string GetMetadataJsonUrl(string normalizedBaseUrl)
    {
        string baseUrl = NormalizeModelUrl(normalizedBaseUrl);
        return $"{baseUrl}metadata.json";
    }
}

/// <summary>
/// Google Teachable Machine metadata.json 的結構描述。
/// </summary>
public sealed record TeachableMachineMetadata(
    string ModelName,
    IReadOnlyList<string> Labels,
    int ImageSize,
    string? TmVersion = null,
    string? TfjsVersion = null,
    string? PackageName = null);

/// <summary>
/// 單一類別的辨識機率結果。
/// </summary>
public sealed record VisionPredictionItem(string ClassName, double Probability);

/// <summary>
/// 單次影像推論結果。
/// </summary>
public sealed record VisionInferenceResult(
    DateTimeOffset Timestamp,
    string Source,
    IReadOnlyList<VisionPredictionItem> Predictions)
{
    public VisionPredictionItem? TopPrediction =>
        Predictions.Count == 0
            ? null
            : Predictions.OrderByDescending(p => p.Probability).First();
}

/// <summary>
/// 視覺分類標籤對應到 FX3U PLC Y 接點的規則。
/// </summary>
public sealed class VisionPlcRule
{
    public VisionPlcRule(string label, int? yPointIndex = null)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            throw new ArgumentException("標籤名稱不可為空白。", nameof(label));
        }

        if (yPointIndex is < 0 or >= 16)
        {
            throw new ArgumentOutOfRangeException(nameof(yPointIndex), "Y 接點索引必須介於 0 到 15 之間。");
        }

        Label = label;
        YPointIndex = yPointIndex;
    }

    public string Label { get; }

    /// <summary>
    /// 對應的 FX3U Y 接點索引（0~15 對應 Y0~Y7, Y10~Y17）；null 表示不輸出。
    /// </summary>
    public int? YPointIndex { get; set; }
}

/// <summary>
/// 視覺推論評估與 PLC 連動結果。
/// </summary>
public sealed record VisionEvaluationOutcome(
    string? TopLabel,
    double TopProbability,
    bool MeetsThreshold,
    bool IsStable,
    string? TriggeredLabel,
    int? TriggeredYIndex,
    bool PlcApplied,
    string Summary);
