using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System;
using System.Collections.Generic;

public class TranslatorService
{
    private readonly string _endpoint = "https://api.cognitive.microsofttranslator.com/translate?api-version=3.0";
    private readonly string _key;
    private readonly string _region;
    private readonly HttpClient _http;

    public TranslatorService(string key, string region, HttpClient httpClient = null)
    {
        _key = key;
        _region = region;
        _http = httpClient ?? new HttpClient();
    }

    public async Task<string> TranslateAsync(string text, string from, string to)
    {
        to = string.IsNullOrWhiteSpace(to) ? "tr" : to;
        if (string.IsNullOrWhiteSpace(_key) || string.IsNullOrWhiteSpace(_region))
        {
            return await TranslateWithLibreTranslateAsync(text, from, to);
        }
        var url = string.IsNullOrWhiteSpace(from)
            ? $"{_endpoint}&to={to}"
            : $"{_endpoint}&from={from}&to={to}";
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("Ocp-Apim-Subscription-Key", _key);
        request.Headers.Add("Ocp-Apim-Subscription-Region", _region);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        var body = new[] { new { Text = text } };
        var json = JsonSerializer.Serialize(body);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var err = await response.Content.ReadAsStringAsync();
            throw new Exception($"Çeviri hatası (Azure): {(int)response.StatusCode} {response.ReasonPhrase} {err}");
        }
        var content = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(content);
        var root = doc.RootElement;
        var translations = root[0].GetProperty("translations");
        var translatedText = translations[0].GetProperty("text").GetString() ?? string.Empty;
        return translatedText;
    }

    private static string MapLanguageForLibre(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "auto";
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"zh-Hans", "zh"},
            {"zh-CN", "zh"}
        };
        return map.TryGetValue(code, out var m) ? m : code;
    }

    private static string NormalizeTranslateEndpoint(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return string.Empty;
        if (url.EndsWith("/translate", StringComparison.OrdinalIgnoreCase)) return url;
        if (url.EndsWith("/", StringComparison.Ordinal)) return url + "translate";
        return url + "/translate";
    }

    private async Task<string> TranslateWithLibreTranslateAsync(string text, string from, string to)
    {
        var endpoint = Environment.GetEnvironmentVariable("LIBRETRANSLATE_ENDPOINT");
        var apiKey = Environment.GetEnvironmentVariable("LIBRETRANSLATE_API_KEY");
        var src = MapLanguageForLibre(from);
        var tgt = MapLanguageForLibre(to);
        var endpoints = new List<string>();
        var normalized = NormalizeTranslateEndpoint(endpoint);
        if (!string.IsNullOrWhiteSpace(normalized)) endpoints.Add(normalized);
        
        // Ücretsiz açık kaynaklı instance'lar
        endpoints.Add("https://translate.terraprint.co/translate");
        endpoints.Add("https://lt.vern.cc/translate");
        endpoints.Add("https://translate.fedilab.app/translate");
        endpoints.Add("https://libretranslate.com/translate"); // Resmi sunucu (genelde anahtar ister)
        endpoints.Add("https://translate.argosopentech.com/translate");
        endpoints.Add("https://libretranslate.de/translate");

        var errors = new List<string>();
        foreach (var url in endpoints)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            object bodyObj = string.IsNullOrWhiteSpace(apiKey)
                ? new { q = text, source = src, target = tgt, format = "text" }
                : new { q = text, source = src, target = tgt, format = "text", api_key = apiKey };
            var json = JsonSerializer.Serialize(bodyObj);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request);
            }
            catch (Exception ex)
            {
                errors.Add($"İstek başarısız: {url} {ex.Message}");
                continue;
            }
            var content = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode)
            {
                var ct = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
                if (!ct.Contains("json", StringComparison.OrdinalIgnoreCase))
                {
                    // Bazı sunucular 200 OK ile HTML hata sayfası dönüyor
                    var preview = content.Length > 200 ? content.Substring(0, 200) : content;
                    errors.Add($"Beklenen JSON değil: '{ct}' içerik: {preview} @ {url}");
                    continue;
                }
                try
                {
                    using var doc = JsonDocument.Parse(content);
                    var root = doc.RootElement;
                    var translated = root.GetProperty("translatedText").GetString() ?? string.Empty;
                    return translated;
                }
                catch (JsonException je)
                {
                    var preview = content.Length > 200 ? content.Substring(0, 200) : content;
                    errors.Add($"JSON ayrıştırma hatası: {je.Message} içerik: {preview} @ {url}");
                    continue;
                }
            }
            else
            {
                errors.Add($"({(int)response.StatusCode}) {response.ReasonPhrase} {content} @ {url}");
                if (response.StatusCode == System.Net.HttpStatusCode.BadRequest && string.IsNullOrWhiteSpace(apiKey))
                {
                    continue;
                }
            }
        }
        
        // Eğer tüm LibreTranslate sunucuları başarısız olursa MyMemory API'yi dene
        try 
        {
            return await TranslateWithMyMemoryAsync(text, from, to);
        }
        catch (Exception ex)
        {
            errors.Add("MyMemory API başarısız: " + ex.Message);
        }

        throw new Exception("Tüm çeviri servisleri başarısız oldu. Lütfen internet bağlantınızı kontrol edin veya bir API anahtarı edinin. Detaylar: " + string.Join(" | ", errors));
    }

    private async Task<string> TranslateWithMyMemoryAsync(string text, string from, string to)
    {
        // MyMemory API: https://mymemory.translated.net/doc/spec.php
        // GET https://api.mymemory.translated.net/get?q=Hello World!&langpair=en|it
        var src = string.IsNullOrWhiteSpace(from) || from == "auto" ? "en" : from;
        var tgt = string.IsNullOrWhiteSpace(to) ? "tr" : to;
        var langpair = $"{src}|{tgt}";
        var url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={langpair}";
        
        var response = await _http.GetAsync(url);
        response.EnsureSuccessStatusCode();
        var content = await response.Content.ReadAsStringAsync();
        
        using var doc = JsonDocument.Parse(content);
        var root = doc.RootElement;
        var responseData = root.GetProperty("responseData");
        var translatedText = responseData.GetProperty("translatedText").GetString();
        
        if (string.IsNullOrWhiteSpace(translatedText))
            throw new Exception("MyMemory boş yanıt döndü.");
            
        return translatedText;
    }
}
