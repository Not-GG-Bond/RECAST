using System;
using System.Collections.Generic;
using System.Globalization;

namespace PSAICanvas {
    public enum ModelPriceState { Unknown, Free, CreditsPerImage, CreditsPerGroup }
    public enum ModelPriceConfidence { Unknown, DirectoryReference, PreflightEstimate, Exact }

    public sealed class ModelPriceInfo {
        public ModelPriceState State { get; private set; }
        public decimal Credits { get; private set; }
        public int GenerationBatchSize { get; private set; }
        public string Source { get; private set; }
        public string Reason { get; private set; }
        public ModelPriceConfidence Confidence { get; private set; }
        public bool IsReference { get { return Confidence == ModelPriceConfidence.DirectoryReference; } }
        public bool IsPreflight { get { return Confidence == ModelPriceConfidence.PreflightEstimate; } }
        public bool IsRequestTotal { get; private set; }

        public bool Known { get { return State != ModelPriceState.Unknown; } }
        public bool IsGroup { get { return State == ModelPriceState.CreditsPerGroup; } }

        public static ModelPriceInfo Unknown(string source, string reason, int batch) {
            return new ModelPriceInfo { State = ModelPriceState.Unknown, Source = source ?? "", Reason = reason ?? "价格未提供", Confidence = ModelPriceConfidence.Unknown, GenerationBatchSize = batch < 1 ? 1 : batch };
        }

        public string Display(int count) {
            count = count < 1 ? 1 : count;
            int batch = GenerationBatchSize < 1 ? 1 : GenerationBatchSize;
            if (State == ModelPriceState.Free) return batch > 1 ? "免费 · 每组 " + batch + " 张" : "免费";
            if (IsRequestTotal) return "本次官方估价 " + Number(Credits) + " 积分";
            string prefix = Confidence == ModelPriceConfidence.DirectoryReference ? "目录参考价 " : Confidence == ModelPriceConfidence.PreflightEstimate ? "官方估价 " : "";
            string suffix = Confidence == ModelPriceConfidence.DirectoryReference ? " · 本次约 " : " · 本次 ";
            decimal total = IsRequestTotal ? Credits : Credits * count;
            if (State == ModelPriceState.CreditsPerImage) return prefix + Number(Credits) + " 积分/张" + suffix + Number(total) + " 积分";
            if (State == ModelPriceState.CreditsPerGroup) {
                // The host count is the number of submitted jobs. A fixed-batch
                // model returns its batch for each job, so two requested jobs
                // cost two groups even when they yield eight images.
                return prefix + Number(Credits) + " 积分/组 · 每组 " + batch + " 张" + suffix + Number(total) + " 积分";
            }
            return batch > 1 ? "价格未知 · 每组 " + batch + " 张" : "价格未知";
        }

        static string Number(decimal value) { return value.ToString("0.##", CultureInfo.InvariantCulture); }

        public static ModelPriceInfo FromModel(IDictionary<string, object> model, string channel) {
            if (model == null) return Unknown(channel, "模型未提供价格信息", 1);
            int batch = Integer(model, "generationBatchSize");
            if (batch < 1) batch = Integer(Object(model, "capabilities"), "generationBatchSize");
            if (batch < 1) batch = 1;
            string source = channel ?? "";
            IDictionary<string, object> pricing = Object(model, "pricing") ?? Object(model, "price");
            bool explicitFree = Boolean(model, "free") || Boolean(model, "isFree") || Boolean(pricing, "free") || StringEquals(Text(model, "priceUnit"), "free") || StringEquals(Text(pricing, "unit"), "free");
            if (explicitFree) return new ModelPriceInfo { State = ModelPriceState.Free, GenerationBatchSize = batch, Source = source, Reason = "官方目录明确标记免费" };

            decimal value;
            if (TryDecimal(model, "creditsPerGroup", out value) || TryDecimal(model, "groupCredits", out value) || TryDecimal(pricing, "creditsPerGroup", out value) || TryDecimal(pricing, "groupCredits", out value))
                return CreditsInfo(ModelPriceState.CreditsPerGroup, value, source, batch, "官方目录提供组价");
            if (TryDecimal(model, "creditsPerImage", out value) || TryDecimal(model, "creditCostPerImage", out value) || TryDecimal(pricing, "creditsPerImage", out value) || TryDecimal(pricing, "creditCostPerImage", out value))
                return CreditsInfo(ModelPriceState.CreditsPerImage, value, source, batch, "官方目录提供单张图片价格");

            string unit = Text(model, "priceUnit");
            if (String.IsNullOrEmpty(unit)) unit = Text(pricing, "unit");
            if ((StringEquals(unit, "image") || StringEquals(unit, "per_image") || StringEquals(unit, "张")) && (TryDecimal(model, "creditCost", out value) || TryDecimal(pricing, "creditCost", out value)))
                return CreditsInfo(ModelPriceState.CreditsPerImage, value, source, batch, "官方目录明确标注图片单价");
            if ((StringEquals(unit, "group") || StringEquals(unit, "per_group") || StringEquals(unit, "组")) && (TryDecimal(model, "creditCost", out value) || TryDecimal(pricing, "creditCost", out value)))
                return CreditsInfo(ModelPriceState.CreditsPerGroup, value, source, batch, "官方目录明确标注组价");

            // estimatedCredits is accepted only when its unit is explicit. A dry-run
            // estimate without a unit is not a stable model price and must remain unknown.
            string estimateUnit = Text(model, "estimatedCreditsUnit");
            if (String.IsNullOrEmpty(estimateUnit)) estimateUnit = Text(pricing, "estimatedCreditsUnit");
            if (StringEquals(estimateUnit, "image") && TryDecimal(model, "estimatedCredits", out value))
                return CreditsInfo(ModelPriceState.CreditsPerImage, value, source, batch, "官方图片预检明确标注单张费用");
            if (StringEquals(estimateUnit, "group") && TryDecimal(model, "estimatedCredits", out value))
                return CreditsInfo(ModelPriceState.CreditsPerGroup, value, source, batch, "官方图片预检明确标注组价");
            return Unknown(source, "没有可核验的图片单价或组价", batch);
        }

        // `models --full` is a model-level catalogue, not a size-specific quote.
        // Flowith's creditCost is the charge for one submitted image job. Keep it
        // visible as a directory reference and never present it as an exact
        // per-resolution price; the submit-time dry-run remains authoritative.
        public static ModelPriceInfo FromFlowithCatalog(IDictionary<string, object> model) {
            if (model == null) return Unknown("flowith-catalog", "Flowith 目录未提供模型", 1);
            int batch = Integer(model, "generationBatchSize");
            if (batch < 1) batch = Integer(Object(model, "capabilities"), "generationBatchSize");
            if (batch < 1) batch = 1;
            if (Boolean(model, "free") || Boolean(model, "isFree") || Boolean(Object(model, "pricing"), "free"))
                return new ModelPriceInfo { State = ModelPriceState.Free, Source = "Flowith models --full", Reason = "官方目录明确标记免费", Confidence = ModelPriceConfidence.DirectoryReference, GenerationBatchSize = batch };
            decimal value;
            if (TryDecimal(model, "creditCost", out value) && value > 0)
                return Reference(ModelPriceState.CreditsPerGroup, value, batch, "Flowith models --full", "Flowith 官方目录任务参考价；提交前以本次预检为准");
            // Some cached catalogue snapshots expose the same value under an
            // estimatedCredits field. It is still a reference until tied to a
            // concrete request, size and count.
            if (TryDecimal(model, "estimatedCredits", out value) && value > 0)
                return Reference(ModelPriceState.CreditsPerGroup, value, batch, "Flowith models --full", "Flowith 目录参考估价；提交前以本次预检为准");
            return Unknown("Flowith models --full", "官方目录未提供图片任务价格", batch);
        }

        // A dry-run estimate belongs to one concrete request. It must not be
        // reused as a model-wide price or multiplied a second time by the UI.
        public static ModelPriceInfo FromPreflight(IDictionary<string, object> result, int batch, string source) {
            decimal value;
            if (result == null || !TryDecimal(result, "estimatedCredits", out value) || value <= 0)
                return Unknown(source ?? "preflight", "本次预检未提供可信的图片费用", batch);
            return new ModelPriceInfo { State = ModelPriceState.CreditsPerGroup, Credits = value, GenerationBatchSize = batch < 1 ? 1 : batch, Source = source ?? "preflight", Reason = "当前请求的官方费用预检", Confidence = ModelPriceConfidence.PreflightEstimate, IsRequestTotal = true };
        }

        static ModelPriceInfo CreditsInfo(ModelPriceState state, decimal value, string source, int batch, string reason) {
            if (value < 0 || value == Decimal.MaxValue || value == Decimal.MinValue) return Unknown(source, "价格数值无效", batch);
            return new ModelPriceInfo { State = value == 0 ? ModelPriceState.Unknown : state, Credits = value, GenerationBatchSize = batch, Source = source, Reason = value == 0 ? "零值未能证明免费" : reason, Confidence = value == 0 ? ModelPriceConfidence.Unknown : ModelPriceConfidence.Exact };
        }

        static ModelPriceInfo Reference(ModelPriceState state, decimal value, int batch, string source, string reason) {
            return new ModelPriceInfo { State = value <= 0 ? ModelPriceState.Unknown : state, Credits = value, GenerationBatchSize = batch, Source = source, Reason = value <= 0 ? "目录价格无效" : reason, Confidence = value <= 0 ? ModelPriceConfidence.Unknown : ModelPriceConfidence.DirectoryReference };
        }

        static IDictionary<string, object> Object(IDictionary<string, object> value, string key) { object result; return value != null && value.TryGetValue(key, out result) ? result as IDictionary<string, object> : null; }
        static string Text(IDictionary<string, object> value, string key) { object result; return value != null && value.TryGetValue(key, out result) && result != null ? Convert.ToString(result, CultureInfo.InvariantCulture) : ""; }
        static bool Boolean(IDictionary<string, object> value, string key) { object result; return value != null && value.TryGetValue(key, out result) && result is bool && (bool)result; }
        static int Integer(IDictionary<string, object> value, string key) { decimal number; return TryDecimal(value, key, out number) && number >= 1 && number <= Int32.MaxValue ? (int)number : 0; }
        static bool TryDecimal(IDictionary<string, object> value, string key, out decimal number) {
            number = 0; object raw;
            if (value == null || !value.TryGetValue(key, out raw) || raw == null) return false;
            if (raw is decimal) { number = (decimal)raw; return true; }
            if (raw is double && (Double.IsNaN((double)raw) || Double.IsInfinity((double)raw))) return false;
            return Decimal.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }
        static bool StringEquals(string value, string expected) { return String.Equals(value, expected, StringComparison.OrdinalIgnoreCase); }
    }
}
