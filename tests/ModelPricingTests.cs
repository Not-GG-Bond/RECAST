using System;
using System.Collections.Generic;
using PSAICanvas;

class ModelPricingTests {
    static int checks;
    static void Check(bool value, string message) {
        if (!value) throw new Exception(message);
        checks++;
        Console.WriteLine("PASS " + message);
    }

    static Dictionary<string, object> Map(params object[] values) {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < values.Length; i += 2) result[(string)values[i]] = values[i + 1];
        return result;
    }

    static int Main() {
        try {
            var image = ModelPriceInfo.FromModel(Map("creditsPerImage", 8m), "cloud");
            Check(image.State == ModelPriceState.CreditsPerImage, "explicit image price is accepted");
            Check(image.Display(2) == "8 积分/张 · 本次 16 积分", "image price scales with requested count");

            var fixedBatch = ModelPriceInfo.FromModel(Map("creditsPerGroup", 28m, "generationBatchSize", 4), "dreamina");
            Check(fixedBatch.State == ModelPriceState.CreditsPerGroup && fixedBatch.GenerationBatchSize == 4, "fixed four-image group price is preserved");
            Check(fixedBatch.Display(2) == "28 积分/组 · 每组 4 张 · 本次 56 积分", "group price follows submitted job count, not output image count");

            var free = ModelPriceInfo.FromModel(Map("isFree", true, "generationBatchSize", 4), "flowith");
            Check(free.State == ModelPriceState.Free && free.Display(1) == "免费 · 每组 4 张", "explicit free metadata is shown with fixed batch");

            Check(ModelPriceInfo.FromModel(Map("estimatedCredits", 0m), "flowith").State == ModelPriceState.Unknown, "zero estimate is not treated as free");
            Check(ModelPriceInfo.FromModel(Map("estimatedCredits", 28m), "dreamina").State == ModelPriceState.Unknown, "unitless estimate remains unknown");
            Check(ModelPriceInfo.FromModel(Map("balance", 100m, "promptCredits", 2m), "libtv").State == ModelPriceState.Unknown, "balance and text costs are not image pricing");
            Check(ModelPriceInfo.FromModel(Map("creditCost", 8m, "priceUnit", "image"), "cloud").Display(1) == "8 积分/张 · 本次 8 积分", "explicit credit unit is accepted");
            Check(ModelPriceInfo.FromModel(Map("creditCost", 28m), "libtv").State == ModelPriceState.Unknown, "LibTV unqualified cost is not fabricated");
            var reference = ModelPriceInfo.FromFlowithCatalog(Map("estimatedCredits", 45m));
            Check(reference.IsReference && reference.Display(2).Contains("本次约 90 积分"), "official normalized Flowith catalogue is displayed as reference, not an exact size quote");
            Check(ModelPriceInfo.FromFlowithCatalog(Map("creditCost", 28m, "generationBatchSize", 4)).Display(2).Contains("每组 4 张 · 本次约 56 积分"), "catalogue group pricing counts submitted jobs");
            Check(ModelPriceInfo.FromFlowithCatalog(Map("estimatedCredits", 0m)).State == ModelPriceState.Unknown, "rounded zero catalogue price never proves free");
            var estimate = ModelPriceInfo.FromPreflight(Map("estimatedCredits", 90m), 1, "official dry-run");
            Check(estimate.Display(2) == "本次官方估价 90 积分", "request total is not multiplied twice or mislabeled as group price");
            Console.WriteLine("TOTAL " + checks + " focused model pricing assertions; offline only");
            return 0;
        } catch (Exception error) {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
