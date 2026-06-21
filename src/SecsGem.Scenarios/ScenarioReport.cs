using System.Net;
using System.Text;

namespace SecsGem.Scenarios;

/// <summary>將場景執行結果彙整為 HTML 報告（乾淨閱讀風格 + pass/fail 訊號）。</summary>
public static class ScenarioReport
{
    public static string Build(IReadOnlyList<ScenarioResult> results, DateTime generatedAt)
    {
        var total = results.Count;
        var passed = results.Count(r => r.Ok);
        var totalSteps = results.Sum(r => r.Steps.Count);
        var passedSteps = results.Sum(r => r.Steps.Count(s => s.Ok));

        var sb = new StringBuilder();
        sb.Append("""
<!DOCTYPE html><html lang="zh-Hant"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>SECS/GEM 模擬器 — 場景驗證報告</title>
<style>
 body{font-family:"Noto Sans TC",system-ui,sans-serif;color:#1a1a1a;background:#fff;line-height:1.7;max-width:960px;margin:0 auto;padding:24px}
 h1{font-size:1.7rem;border-bottom:2px solid #eee;padding-bottom:8px}
 h2{font-size:1.2rem;margin-top:28px}
 table{border-collapse:collapse;width:100%;margin:10px 0;font-size:.92rem}
 th,td{border:1px solid #ddd;padding:6px 9px;text-align:left;vertical-align:top}
 th{background:#fafafa}
 .ok{color:#127a2b;font-weight:600}.fail{color:#b00020;font-weight:600}
 .muted{color:#777}.mono{font-family:ui-monospace,Consolas,monospace;font-size:.85rem}
 details{margin:6px 0}summary{cursor:pointer;color:#555}
 .trace{white-space:pre-wrap;background:#fafafa;border:1px solid #eee;padding:8px;font-family:ui-monospace,Consolas,monospace;font-size:.8rem}
 .pill{display:inline-block;padding:1px 8px;border-radius:10px;font-size:.8rem}
</style></head><body>
""");
        sb.Append($"<h1>SECS/GEM 模擬器 — 場景驗證報告</h1>");
        sb.Append($"<p class=\"muted\">產生時間：{generatedAt:yyyy-MM-dd HH:mm:ss}　|　全部經真實 TCP loopback（127.0.0.1）執行</p>");

        var summaryClass = passed == total ? "ok" : "fail";
        sb.Append("<h2>總覽</h2><table><tr><th>項目</th><th>結果</th></tr>");
        sb.Append($"<tr><td>場景</td><td class=\"{summaryClass}\">{passed} / {total} 通過</td></tr>");
        sb.Append($"<tr><td>步驟</td><td>{passedSteps} / {totalSteps} 通過</td></tr></table>");

        foreach (var r in results)
        {
            var cls = r.Ok ? "ok" : "fail";
            var mark = r.Ok ? "✓ PASS" : "✗ FAIL";
            sb.Append($"<h2><span class=\"{cls}\">{mark}</span>　{Esc(r.Name)} <span class=\"muted\">({r.ElapsedMs} ms)</span></h2>");
            if (!string.IsNullOrEmpty(r.Description)) sb.Append($"<p class=\"muted\">{Esc(r.Description!)}</p>");
            if (r.Error != null) sb.Append($"<p class=\"fail\">錯誤：{Esc(r.Error)}</p>");

            if (r.Steps.Count > 0)
            {
                sb.Append("<table><tr><th>#</th><th>Op</th><th>說明</th><th>結果</th><th>細節</th></tr>");
                foreach (var s in r.Steps)
                {
                    var sc = s.Ok ? "ok" : "fail";
                    sb.Append($"<tr><td>{s.Index}</td><td class=\"mono\">{Esc(s.Op)}</td><td>{Esc(s.Desc ?? "")}</td>" +
                              $"<td class=\"{sc}\">{(s.Ok ? "✓" : "✗")}</td><td>{Esc(s.Detail)}</td></tr>");
                }
                sb.Append("</table>");
            }

            if (r.Trace.Count > 0)
            {
                sb.Append("<details><summary>訊息追蹤（")
                  .Append(r.Trace.Count).Append(" 筆）</summary><div class=\"trace\">");
                foreach (var t in r.Trace) sb.Append(Esc(t)).Append('\n');
                sb.Append("</div></details>");
            }
        }

        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static string Esc(string s) => WebUtility.HtmlEncode(s);
}
