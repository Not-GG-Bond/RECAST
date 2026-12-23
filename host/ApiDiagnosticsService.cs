using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading.Tasks;

namespace PSAICanvas {
// Isolated Model service for API endpoint latency diagnostics (MVVM: stable contract).
public static class ApiDiagnosticsService {
    public static Task<object> PingAsync(string rawUrl, IDictionary<string, object> settings) {
        string url = string.IsNullOrWhiteSpace(rawUrl)
            ? Json.Str(settings, "baseUrl", ModelCatalog.DefaultBaseUrl)
            : rawUrl.Trim();
        var uri = ApiClient.ValidateUrl(url);
        return Task.Run(() => {
            var sw = Stopwatch.StartNew();
            try {
                var req = (HttpWebRequest)WebRequest.Create(uri);
                req.Method = "HEAD";
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.AllowAutoRedirect = true;
                try {
                    using (var resp = (HttpWebResponse)req.GetResponse()) {
                        sw.Stop();
                        return BuildOk((int)sw.ElapsedMilliseconds, (int)resp.StatusCode);
                    }
                } catch (WebException wex) {
                    sw.Stop();
                    var errResp = wex.Response as HttpWebResponse;
                    if (errResp != null) {
                        int code = (int)errResp.StatusCode;
                        errResp.Dispose();
                        return BuildOk((int)sw.ElapsedMilliseconds, code);
                    }
                    return (object)new { ok = false, ms = (int)sw.ElapsedMilliseconds, error = wex.Message };
                }
            } catch (Exception ex) {
                sw.Stop();
                return (object)new { ok = false, ms = (int)sw.ElapsedMilliseconds, error = ex.Message };
            }
        });
    }

    static object BuildOk(int ms, int statusCode) {
        return new {
            ok = true,
            ms = ms,
            statusCode = statusCode,
            grade = ms < 300 ? "极速" : ms < 800 ? "正常" : "偏慢"
        };
    }
}
}
