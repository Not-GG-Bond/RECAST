using System;
using System.Collections.Generic;

namespace PSAICanvas {
// Isolated Model service for generation usage analytics (MVVM: stable contract).
public static class UsageStatsService {
    public static Dictionary<string, object> Compute(IEnumerable<FillResult> results, DateTime now) {
        var today = now.Date;
        var weekAgo = today.AddDays(-6);
        int todayCount = 0, weekCount = 0, today4k = 0, totalCount = 0;
        if (results != null) {
            foreach (var r in results) {
                totalCount++;
                DateTime created;
                if (!DateTime.TryParse(r.Created, out created)) continue;
                if (created.Date == today) {
                    todayCount++;
                    if (string.Equals(Json.Str(r.Meta, "requestedResolution"), "4K", StringComparison.OrdinalIgnoreCase))
                        today4k++;
                }
                if (created.Date >= weekAgo) weekCount++;
            }
        }
        return new Dictionary<string, object> {
            { "todayCount", todayCount },
            { "weekCount", weekCount },
            { "today4k", today4k },
            { "totalCount", totalCount }
        };
    }
}
}
