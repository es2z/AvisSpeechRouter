using System.Text.RegularExpressions;

namespace AvisSpeechRouter;

/// <summary>
/// 置換ルールを表すレコード
/// </summary>
/// <param name="Priority">優先順位（大きい順に処理）</param>
/// <param name="Pattern">マッチ対象（通常文字列または正規表現）</param>
/// <param name="Replacement">置換先</param>
/// <param name="IsRegex">正規表現かどうか</param>
public record ReplaceRule(int Priority, string Pattern, string Replacement, bool IsRegex);

/// <summary>
/// 棒読みちゃん辞書ファイルの管理クラス
/// </summary>
public class DictionaryManager {
    /// <summary>ReplaceTag.dic の部分一致リスト</summary>
    public List<string> TagPatterns { get; } = [];

    /// <summary>ReplaceTagRegex.dic の正規表現リスト</summary>
    public List<Regex> TagRegexPatterns { get; } = [];

    /// <summary>置換ルールリスト（優先順位の高い順にソート済み）</summary>
    public List<ReplaceRule> ReplaceRules { get; } = [];

    /// <summary>並列処理の最大並列数</summary>
    private const int MaxParallelism = 4;

    /// <summary>
    /// 辞書ファイルを読み込む
    /// </summary>
    public void LoadDictionaries(Settings settings) {
        // 組み込みコマンド（棒読みちゃん用）を先に追加
        var builtInTags = new[]
        {
        "y)", "b)", "h)", "d)", "a)", "r)", "t)", "g)",
        "やまびこ)", "エコー)", "右）", "左）", "両）",
        "声(", "速度(", "音程(", "音量(", "残響(", "教育(", "忘却("
    };
        TagPatterns.AddRange(builtInTags);

        // ReplaceTag.dic 読み込み
        LoadTagDictionary(settings.ReplaceTagDicPath);

        // ReplaceTagRegex.dic 読み込み
        LoadTagRegexDictionary(settings.ReplaceTagRegexDicPath);

        // 置換用辞書の読み込み
        LoadReplaceDictionary(settings.ReplaceStudyDicPath, isRegex: false);
        LoadReplaceDictionary(settings.ReplaceWordDicPath, isRegex: false);
        LoadReplaceDictionary(settings.ReplaceWordRegexDicPath, isRegex: true);

        // 優先順位の高い順（降順）にソート
        ReplaceRules.Sort((a, b) => b.Priority.CompareTo(a.Priority));

        Console.WriteLine($"[INFO] 辞書読み込み完了:");
        Console.WriteLine($"       - TagPatterns: {TagPatterns.Count} 件");
        Console.WriteLine($"       - TagRegexPatterns: {TagRegexPatterns.Count} 件");
        Console.WriteLine($"       - ReplaceRules: {ReplaceRules.Count} 件");
    }

    /// <summary>
    /// ReplaceTag.dic を読み込む（3番目のカラムを部分一致リストに追加）
    /// </summary>
    private void LoadTagDictionary(string path) {
        if (string.IsNullOrEmpty(path)) return;

        foreach (var line in File.ReadLines(path)) {
            if (string.IsNullOrWhiteSpace(line)) continue;

            var columns = line.Split('\t');
            if (columns.Length >= 3 && !string.IsNullOrWhiteSpace(columns[2])) {
                Console.WriteLine($"[DEBUG] TagPattern 読込: '{columns[2]}'");
                TagPatterns.Add(columns[2]);
            }
        }
    }

    /// <summary>
    /// ReplaceTagRegex.dic を読み込む（3番目のカラムを正規表現リストに追加）
    /// </summary>
    private void LoadTagRegexDictionary(string path) {
        if (string.IsNullOrEmpty(path)) return;

        foreach (var line in File.ReadLines(path)) {
            if (string.IsNullOrWhiteSpace(line)) continue;

            var columns = line.Split('\t');
            if (columns.Length >= 3 && !string.IsNullOrWhiteSpace(columns[2])) {
                try {
                    var regex = new Regex(columns[2], RegexOptions.IgnoreCase | RegexOptions.Compiled);
                    TagRegexPatterns.Add(regex);
                } catch (ArgumentException ex) {
                    Console.WriteLine($"[WARN] 無効な正規表現をスキップ: {columns[2]} - {ex.Message}");
                }
            }
        }
    }

    /// <summary>
    /// ReplaceStudy.dic, ReplaceWord.dic, ReplaceWordRegex.dic を読み込む
    /// </summary>
    private void LoadReplaceDictionary(string path, bool isRegex) {
        if (string.IsNullOrEmpty(path)) return;

        foreach (var line in File.ReadLines(path)) {
            if (string.IsNullOrWhiteSpace(line)) continue;

            var columns = line.Split('\t');
            if (columns.Length >= 4) {
                if (!int.TryParse(columns[0], out int priority)) {
                    continue;
                }

                var pattern = columns[2];
                var replacement = columns[3];

                if (string.IsNullOrWhiteSpace(pattern)) continue;

                // 正規表現の場合は有効性を検証
                if (isRegex) {
                    try {
                        _ = new Regex(pattern, RegexOptions.IgnoreCase);
                    } catch (ArgumentException ex) {
                        Console.WriteLine($"[WARN] 無効な正規表現をスキップ: {pattern} - {ex.Message}");
                        continue;
                    }
                }

                ReplaceRules.Add(new ReplaceRule(priority, pattern, replacement, isRegex));
            }
        }
    }

    /// <summary>
    /// テキストがTagPatternsのいずれかを含むかチェック（部分一致、最大4並列）
    /// </summary>
    public bool MatchesTag(string text) {
        if (TagPatterns.Count == 0) return false;

        // 少数の場合は並列化のオーバーヘッドを避ける
        if (TagPatterns.Count <= 10) {
            foreach (var pattern in TagPatterns) {
                Console.WriteLine($"[DEBUG] TagPattern チェック: '{pattern}' in '{text}' = {text.Contains(pattern, StringComparison.OrdinalIgnoreCase)}");
                if (text.Contains(pattern, StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
            }
            return false;
        }

        // 並列処理（最大4並列）
        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism };
        var found = false;

        Parallel.ForEach(TagPatterns, options, (pattern, state) => {
            if (text.Contains(pattern, StringComparison.OrdinalIgnoreCase)) {
                Console.WriteLine($"[DEBUG] TagPattern 一致: '{pattern}' in '{text}'");
                found = true;
                state.Stop();
            }
        });

        return found;
    }

    /// <summary>
    /// テキストがTagRegexPatternsのいずれかにマッチするかチェック（最大4並列）
    /// </summary>
    public bool MatchesTagRegex(string text) {
        if (TagRegexPatterns.Count == 0) return false;

        // 少数の場合は並列化のオーバーヘッドを避ける
        if (TagRegexPatterns.Count <= 10) {
            foreach (var regex in TagRegexPatterns) {
                if (regex.IsMatch(text)) {
                    return true;
                }
            }
            return false;
        }

        // 並列処理（最大4並列）
        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism };
        var found = false;

        Parallel.ForEach(TagRegexPatterns, options, (regex, state) => {
            if (regex.IsMatch(text)) {
                found = true;
                state.Stop();
            }
        });

        return found;
    }

    /// <summary>
    /// 置換ルールを適用してテキストを変換する
    /// </summary>
    public string ApplyReplaceRules(string text) {
        var result = text;

        foreach (var rule in ReplaceRules) {
            try {
                if (rule.IsRegex) {
                    // 正規表現置換
                    var regex = new Regex(rule.Pattern, RegexOptions.IgnoreCase);
                    result = regex.Replace(result, rule.Replacement);
                } else {
                    // 通常の文字列置換（大文字小文字無視、全置換）
                    result = ReplaceIgnoreCase(result, rule.Pattern, rule.Replacement);
                }
            } catch (Exception ex) {
                // 置換エラーは握りつぶして次のルールへ
                Console.WriteLine($"[WARN] 置換エラー: {rule.Pattern} - {ex.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// 大文字小文字を無視した文字列置換（全置換）
    /// </summary>
    private static string ReplaceIgnoreCase(string input, string pattern, string replacement) {
        // StringComparison.OrdinalIgnoreCase を使用した全置換
        var result = input;
        int index = 0;

        while ((index = result.IndexOf(pattern, index, StringComparison.OrdinalIgnoreCase)) >= 0) {
            result = string.Concat(result.AsSpan(0, index), replacement, result.AsSpan(index + pattern.Length));
            index += replacement.Length;
        }

        return result;
    }
}
