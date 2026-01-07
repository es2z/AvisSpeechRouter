using System.Text.Json.Serialization;

namespace AvisSpeechRouter;

/// <summary>
/// settings.json の設定モデル
/// </summary>
public class Settings
{
    /// <summary>受け付けるポート番号</summary>
    [JsonPropertyName("listenPort")]
    public int ListenPort { get; set; } = 10102;

    /// <summary>スローする棒読みちゃんのポート番号</summary>
    [JsonPropertyName("bouyomiPort")]
    public int BouyomiPort { get; set; } = 55544;

    /// <summary>スローするAVIS Speechのポート番号</summary>
    [JsonPropertyName("avisSpeechPort")]
    public int AvisSpeechPort { get; set; } = 10101;

    /// <summary>ReplaceTag.dic のフルパス</summary>
    [JsonPropertyName("replaceTagDicPath")]
    public string ReplaceTagDicPath { get; set; } = "";

    /// <summary>ReplaceTagRegex.dic のフルパス</summary>
    [JsonPropertyName("replaceTagRegexDicPath")]
    public string ReplaceTagRegexDicPath { get; set; } = "";

    /// <summary>ReplaceStudy.dic のフルパス</summary>
    [JsonPropertyName("replaceStudyDicPath")]
    public string ReplaceStudyDicPath { get; set; } = "";

    /// <summary>ReplaceWord.dic のフルパス</summary>
    [JsonPropertyName("replaceWordDicPath")]
    public string ReplaceWordDicPath { get; set; } = "";

    /// <summary>ReplaceWordRegex.dic のフルパス</summary>
    [JsonPropertyName("replaceWordRegexDicPath")]
    public string ReplaceWordRegexDicPath { get; set; } = "";
}

// Native AOT用のJsonSerializerContext
[JsonSerializable(typeof(Settings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
public partial class SettingsJsonContext : JsonSerializerContext
{
}
