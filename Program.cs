using System.Net;
using System.Text.Json;
using AvisSpeechRouter;

// アプリケーション名
const string AppName = "AVIS Speech Router";
const string SettingsFileName = "settings.json";

Console.WriteLine($"=== {AppName} ===");
Console.WriteLine();

// 実行ファイルと同じディレクトリにあるsettings.jsonを探す
var exeDirectory = AppContext.BaseDirectory;
var settingsPath = Path.Combine(exeDirectory, SettingsFileName);

// settings.json の読み込み
Settings settings;
if (!File.Exists(settingsPath))
{
    // settings.json が存在しない場合はテンプレートを作成して終了
    var defaultSettings = new Settings
    {
        ListenPort = 10102,
        BouyomiPort = 55544,
        AvisSpeechPort = 10101,
        ReplaceTagDicPath = @"C:\BouyomiChan\ReplaceTag.dic",
        ReplaceTagRegexDicPath = @"C:\BouyomiChan\ReplaceTagRegex.dic",
        ReplaceStudyDicPath = @"C:\BouyomiChan\ReplaceStudy.dic",
        ReplaceWordDicPath = @"C:\BouyomiChan\ReplaceWord.dic",
        ReplaceWordRegexDicPath = @"C:\BouyomiChan\ReplaceWordRegex.dic"
    };

    var json = JsonSerializer.Serialize(defaultSettings, SettingsJsonContext.Default.Settings);
    File.WriteAllText(settingsPath, json);

    Console.WriteLine($"[ERROR] 設定ファイルが見つかりません。");
    Console.WriteLine($"        テンプレートファイルを作成しました: {settingsPath}");
    Console.WriteLine($"        設定を編集してから再度起動してください。");
    Console.WriteLine();
    Console.WriteLine("何かキーを押すと終了します...");
    Console.ReadKey();
    return 1;
}

try
{
    var json = File.ReadAllText(settingsPath);
    settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.Settings)
        ?? throw new InvalidOperationException("設定ファイルの解析に失敗しました。");
    Console.WriteLine($"[INFO] 設定ファイル読み込み完了: {settingsPath}");
}
catch (Exception ex)
{
    Console.WriteLine($"[ERROR] 設定ファイルの読み込みに失敗しました: {ex.Message}");
    Console.WriteLine();
    Console.WriteLine("何かキーを押すと終了します...");
    Console.ReadKey();
    return 1;
}

// 辞書ファイルの存在チェック
var dicFiles = new[]
{
    ("ReplaceTag.dic", settings.ReplaceTagDicPath),
    ("ReplaceTagRegex.dic", settings.ReplaceTagRegexDicPath),
    ("ReplaceStudy.dic", settings.ReplaceStudyDicPath),
    ("ReplaceWord.dic", settings.ReplaceWordDicPath),
    ("ReplaceWordRegex.dic", settings.ReplaceWordRegexDicPath)
};

foreach (var (name, path) in dicFiles)
{
    if (!string.IsNullOrEmpty(path) && !File.Exists(path))
    {
        Console.WriteLine($"[ERROR] 辞書ファイルが見つかりません: {name}");
        Console.WriteLine($"        パス: {path}");
        Console.WriteLine();
        Console.WriteLine("何かキーを押すと終了します...");
        Console.ReadKey();
        return 1;
    }
}

// 辞書の読み込み
var dictionary = new DictionaryManager();
try
{
    dictionary.LoadDictionaries(settings);
}
catch (Exception ex)
{
    Console.WriteLine($"[ERROR] 辞書ファイルの読み込みに失敗しました: {ex.Message}");
    Console.WriteLine();
    Console.WriteLine("何かキーを押すと終了します...");
    Console.ReadKey();
    return 1;
}

Console.WriteLine();

// Ctrl+C でのキャンセル処理
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (sender, e) =>
{
    e.Cancel = true;
    cts.Cancel();
    Console.WriteLine();
    Console.WriteLine("[INFO] 終了処理中...");
};

// サーバー起動
using var router = new RouterService(settings, dictionary);
try
{
    await router.StartAsync(cts.Token);
}
catch (HttpListenerException ex)
{
    Console.WriteLine($"[ERROR] サーバー起動エラー: {ex.Message}");
    Console.WriteLine();
    
    if (ex.ErrorCode == 5) // Access Denied
    {
        Console.WriteLine("ヒント: 管理者権限で実行するか、以下のコマンドでURLを予約してください:");
        Console.WriteLine($"  netsh http add urlacl url=http://localhost:{settings.ListenPort}/ user=Everyone");
    }
    
    Console.WriteLine();
    Console.WriteLine("何かキーを押すと終了します...");
    Console.ReadKey();
    return 1;
}
catch (Exception ex)
{
    Console.WriteLine($"[ERROR] 予期しないエラー: {ex.Message}");
    Console.WriteLine();
    Console.WriteLine("何かキーを押すと終了します...");
    Console.ReadKey();
    return 1;
}

return 0;
