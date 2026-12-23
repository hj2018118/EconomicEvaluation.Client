using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace EconomicEvaluation.Client.Services;

public static class TokenEstimator
{
    private static int _maxTokens = 128000;
    private static bool _initialized = false;

    private static readonly HashSet<char> ChineseChars = new HashSet<char>();
    private static readonly HashSet<char> ChinesePunctuations = new HashSet<char>
    {
        '，', '。', '、', '；', '：', '！', '？', '"', '\'',
        '（', '）', '【', '】', '《', '》', '—', '…', '·', '〈', '〉',
        '「', '」', '『', '』', '〖', '〗', '〔', '〕', '｜', '§',
        '；', '：', '！', '？', '、', '。', '·', '～', '…', '—',
        '‘', '’', '“', '”', '（', '）', '〔', '〕', '【', '】',
        '《', '》', '〈', '〉', '「', '」', '『', '』', '．', '／',
        '＼', '～', '：', '；', '！', '？', '（', '）', '｛', '｝',
        '［', '］', '＜', '＞', '＝', '＂', '＇'
    };

    private static readonly HashSet<char> EnglishPunctuations = new HashSet<char>
    {
        ',', '.', ':', ';', '!', '?', '"', '\'', '(', ')', '[', ']',
        '{', '}', '-', '_', '=', '+', '*', '/', '\\', '@', '#',
        '$', '%', '^', '&', '<', '>', '|', '~', '`'
    };

    static TokenEstimator()
    {
        PopulateChineseChars();
        InitializeFromConfig();
    }

    private static void InitializeFromConfig()
    {
        if (_initialized) return;
        
        try
        {
            var settings = EconomicEvaluation.Client.Configuration.ConfigManager.Settings;
            if (settings.MaxPromptTokens > 0)
            {
                _maxTokens = settings.MaxPromptTokens;
                System.Diagnostics.Debug.WriteLine($"[TokenEstimator] 从配置加载MaxTokens: {_maxTokens}");
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"[TokenEstimator] 使用默认MaxTokens: {_maxTokens}");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[TokenEstimator] 无法从配置加载MaxTokens，使用默认值: {ex.Message}");
        }
        
        _initialized = true;
    }

    private static int MaxTokens => _maxTokens;

    private static void PopulateChineseChars()
    {
        for (char c = '\u4E00'; c <= '\u9FFF'; c++)
            ChineseChars.Add(c);
        for (char c = '\u3400'; c <= '\u4DBF'; c++)
            ChineseChars.Add(c);
    }

    public static int EstimateTokens(string text)
    {
        if (string.IsNullOrEmpty(text))
            return 0;

        int tokens = 0;
        StringBuilder englishWordBuffer = new StringBuilder();
        int digitCount = 0;
        int englishPunctuationCount = 0;

        foreach (char c in text)
        {
            if (IsChineseChar(c))
            {
                tokens += HandlePending(englishWordBuffer, ref digitCount, ref englishPunctuationCount);
                tokens += 2;
            }
            else if (ChinesePunctuations.Contains(c))
            {
                tokens += HandlePending(englishWordBuffer, ref digitCount, ref englishPunctuationCount);
                tokens += 1;
            }
            else if (char.IsLetter(c))
            {
                englishWordBuffer.Append(c);
            }
            else if (char.IsDigit(c))
            {
                tokens += HandlePending(englishWordBuffer, ref digitCount, ref englishPunctuationCount);
                digitCount++;
            }
            else if (EnglishPunctuations.Contains(c))
            {
                tokens += HandlePending(englishWordBuffer, ref digitCount, ref englishPunctuationCount);
                englishPunctuationCount++;
            }
            else if (char.IsWhiteSpace(c))
            {
                tokens += HandlePending(englishWordBuffer, ref digitCount, ref englishPunctuationCount);
            }
            else
            {
                tokens += HandlePending(englishWordBuffer, ref digitCount, ref englishPunctuationCount);
                tokens += 2;
            }
        }

        tokens += HandlePending(englishWordBuffer, ref digitCount, ref englishPunctuationCount);

        return Math.Max(tokens, 1);
    }

    private static int HandlePending(StringBuilder wordBuffer, ref int digitCount, ref int punctuationCount)
    {
        int tokens = 0;

        if (wordBuffer.Length > 0)
        {
            int wordLength = wordBuffer.Length;
            tokens += (int)Math.Ceiling(wordLength / 4.0);
            wordBuffer.Clear();
        }

        if (digitCount > 0)
        {
            tokens += (int)Math.Ceiling(digitCount / 2.0);
            digitCount = 0;
        }

        if (punctuationCount > 0)
        {
            tokens += (int)Math.Ceiling(punctuationCount / 2.0);
            punctuationCount = 0;
        }

        return tokens;
    }

    public static bool IsChineseChar(char c)
    {
        return ChineseChars.Contains(c);
    }

    public static bool IsChinesePunctuation(char c)
    {
        return ChinesePunctuations.Contains(c);
    }

    public static bool ExceedsLimit(string text)
    {
        return EstimateTokens(text) > MaxTokens;
    }

    public static bool WouldExceedLimit(string baseText, string additionalText)
    {
        int baseTokens = EstimateTokens(baseText);
        int additionalTokens = EstimateTokens(additionalText);
        return baseTokens + additionalTokens > MaxTokens;
    }

    public static int GetMaxTokens()
    {
        return MaxTokens;
    }

    public static string GetChunkingAdvice(int currentTokens)
    {
        if (currentTokens <= MaxTokens * 0.5)
            return "文本长度适中，无需分块";

        if (currentTokens <= MaxTokens * 0.8)
            return "文本长度较接近限制，建议监控";

        if (currentTokens <= MaxTokens)
            return "文本长度接近限制，建议尽快分块";

        return $"文本已超出限制（{currentTokens} > {MaxTokens}），必须分块";
    }

    public static int CalculateSafeChunkSize(int baseTokens, int overheadTokens = 1000)
    {
        return Math.Max(1, MaxTokens - baseTokens - overheadTokens);
    }

    public static int EstimateTokensWithMargin(string text, int marginPercent = 10)
    {
        int estimated = EstimateTokens(text);
        int margin = (int)(estimated * marginPercent / 100.0);
        return estimated + margin;
    }

    public static string FormatTokenCount(int tokens)
    {
        if (tokens < 1000)
            return $"{tokens} tokens";
        if (tokens < 1000000)
            return $"{(tokens / 1000.0):F1}K tokens";
        return $"{(tokens / 1000000.0):F2}M tokens";
    }
}