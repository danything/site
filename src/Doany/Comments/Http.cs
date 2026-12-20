using System.Globalization;
using System.Text.Json;

namespace Doany.Comments;

/// <summary>API のエラー。{error, message} の JSON 1 種類に揃えて返す</summary>
public sealed class ApiException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

/// <summary>リクエストの読み方 (クエリと JSON の本文)</summary>
public static class Http
{
    static ApiException BadRequest(string message) => new(400, "bad_request", message);

    public static string Str(string? value, int max, string name, bool required = false)
    {
        if (value is null)
            return required ? throw BadRequest($"{name} は必須") : "";
        var trimmed = JsTrim(value);
        if (required && trimmed.Length == 0) throw BadRequest($"{name} は必須");
        // JS の length と同じく UTF-16 の単位で数える (入力欄の maxlength と同じ)
        if (trimmed.Length > max) throw BadRequest($"{name} は {max} 文字まで");
        return trimmed;
    }

    /// <summary>JS の String#trim (画面の .trim() と同じ)。.NET の Trim と違い U+FEFF を落とし、U+0085 などは残す</summary>
    internal static string JsTrim(string s)
    {
        static bool Space(char c) => c is '\t' or '\n' or '\v' or '\f' or '\r' or ' ' or '\u00a0' or '\u1680'
            or (>= '\u2000' and <= '\u200a') or '\u2028' or '\u2029' or '\u202f' or '\u205f' or '\u3000' or '\ufeff';
        var start = 0;
        var end = s.Length;
        while (start < end && Space(s[start])) start++;
        while (end > start && Space(s[end - 1])) end--;
        return s[start..end];
    }

    /// <summary>クエリの整数。無ければ fallback、範囲の外は寄せる。整数でなければ 400</summary>
    public static long IntParam(string? value, long fallback, long min, long max)
    {
        if (string.IsNullOrEmpty(value)) return fallback;
        if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) throw BadRequest("数値で指定する");
        return Math.Clamp(n, min, max);
    }

    /// <summary>パスの id。正の整数でなければ 404</summary>
    public static long IdParam(string value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : throw new ApiException(404, "not_found", "見つからない");

    /// <summary>JSON のオブジェクトを読む。Content-Type は見ない</summary>
    public static async Task<JsonDocument> ReadObject(HttpRequest request)
    {
        JsonDocument? doc = null;
        try
        {
            doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: request.HttpContext.RequestAborted);
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc;
        }
        catch (JsonException)
        {
        }
        doc?.Dispose();
        throw BadRequest("JSON のオブジェクトを送る");
    }

    /// <summary>オブジェクトの項目。無ければ null。同じ名前が複数あれば後ろのもの (JSON.parse と同じ)</summary>
    public static JsonElement? Field(JsonElement obj, string name)
    {
        JsonElement? found = null;
        foreach (var p in obj.EnumerateObject())
            if (p.NameEquals(name)) found = p.Value;
        return found;
    }

    /// <summary>文字列の項目。無いか null なら ""、文字列でなければ 400</summary>
    public static string Str(JsonElement obj, string field, int max, string name, bool required = false)
    {
        var value = Field(obj, field);
        if (value is null || value.Value.ValueKind == JsonValueKind.Null)
            return required ? throw BadRequest($"{name} は必須") : "";
        if (value.Value.ValueKind != JsonValueKind.String) throw BadRequest($"{name} は文字列");
        string? text;
        // 対にならないサロゲート ("\ud800") は .NET の文字列にできないので 400
        try
        {
            text = value.Value.GetString();
        }
        catch (InvalidOperationException)
        {
            throw BadRequest($"{name} を読めない");
        }
        return Str(text, max, name, required);
    }
}
