namespace Moss.Native;

/// <summary>
/// Documented descriptors for optional advanced engines discovered in the
/// OCR Vision AI v13.0 reference (see VISION_REFERENCE_AUDIT.md). These are
/// descriptive only: nothing here loads a model, downloads a runtime, or can
/// be selected for extraction. Each entry stays disabled until it is
/// independently integrated and verified under the Safe Mode test ladder.
/// </summary>
public sealed class OptionalEngineInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>One of: discovered-not-integrated / integrated-not-verified / inference-verified.</summary>
    public string State { get; init; } = "discovered-not-integrated";
    public string ModelPaths { get; init; } = "";
    public string RuntimeRequirement { get; init; } = "";
    public string MemoryRequirement { get; init; } = "";
    public string Licence { get; init; } = "";
    public string Notes { get; init; } = "";

    public string Describe() =>
        $"{Name} · {State}\n  Models: {ModelPaths}\n  Runtime: {RuntimeRequirement}\n  Memory: {MemoryRequirement}\n  Licence: {Licence}\n  {Notes}";
}

public static class OptionalEngines
{
    const string ReferenceRoot = @"D:\App Window\OCR Vision AI v13.0";

    public static IReadOnlyList<OptionalEngineInfo> All { get; } =
    [
        new OptionalEngineInfo
        {
            Id = "easyocr",
            Name = "EasyOCR (CRAFT + Arabic recognizer)",
            ModelPaths = $@"{ReferenceRoot}\easyocr_models\craft_mlt_25k.pth (83,152,330 B, sha256 4a5efbfb48b40811…) + arabic.pth (215,400,714 B, sha256 2a9afd42c374deb9…)",
            RuntimeRequirement = "Python + PyTorch CPU (~500 MB runtime). Not installed and NOT downloaded; needs separate approval.",
            MemoryRequirement = "Several hundred MB resident; CPU-only.",
            Licence = "EasyOCR upstream is Apache-2.0; no licence file ships in the reference tree — verify upstream before reuse.",
            Notes = "Disabled. Its centre-y line-grouping technique is already reimplemented in TextTools.GroupBoxesToLines; the engine itself is deferred until accuracy is measured on the MOSS corpus."
        },
        new OptionalEngineInfo
        {
            Id = "qwen-text-correction",
            Name = "Local Qwen text correction (Qwen2.5-3B-Instruct GGUF)",
            ModelPaths = $@"{ReferenceRoot}\models\model.gguf (2,104,932,768 B, sha256 626b4a6678b86442…)",
            RuntimeRequirement = "llama.cpp-compatible GGUF runtime. Not present; no download without separate approval. CPU-only.",
            MemoryRequirement = "≥3 GB free RAM for Q4_K_M weights plus KV cache.",
            Licence = "No licence file ships in the reference tree — verify upstream terms before any reuse.",
            Notes = "Disabled. Future correction must be suggestion-only: original text preserved, changes shown separately, user acceptance required. Recognized text is never rewritten automatically. No cloud providers."
        },
        new OptionalEngineInfo
        {
            Id = "qwen2vl-2b",
            Name = "Qwen2-VL-2B multimodal document analysis",
            ModelPaths = $@"{ReferenceRoot}\models\Qwen2-VL-2B-Instruct-Q4_K_M.gguf (986,047,232 B, sha256 4ef095263343fc12…) + mmproj-Qwen2-VL-2B-Instruct-f16.gguf (1,331,656,192 B, sha256 05cc3ae461a7b6aa…)",
            RuntimeRequirement = "llama.cpp multimodal (vision projector) support. Not present; CPU-only inference would be slow.",
            MemoryRequirement = "≥4–6 GB free RAM; above the current 3.2 GB Safe Mode floor for routine use.",
            Licence = "No licence file ships in the reference tree — verify upstream terms (they vary by release) before any reuse.",
            Notes = "Disabled. The reference source never exercises the vision path (text-only calls). Requires separate approval and its own verification ladder."
        },
        new OptionalEngineInfo
        {
            Id = "qwen25vl-7b",
            Name = "Qwen2.5-VL-7B multimodal document analysis",
            ModelPaths = $@"{ReferenceRoot}\models\Qwen_Qwen2.5-VL-7B-Instruct-IQ3_M.gguf (3,574,010,688 B, sha256 b49fb8ab4ff54dbd…) + mmproj-Qwen_Qwen2.5-VL-7B-Instruct-f16.gguf (1,354,162,912 B, sha256 c24a7f5fcfc68286…)",
            RuntimeRequirement = "llama.cpp multimodal (vision projector) support. Not present; CPU-only inference would be very slow.",
            MemoryRequirement = "≥8 GB free RAM; heavyweight — deferred until separately approved.",
            Licence = "No licence file ships in the reference tree — verify upstream terms before any reuse.",
            Notes = "Disabled. Same constraints as the 2B model, with higher memory cost."
        }
    ];
}

/// <summary>
/// Future contract for local text correction. Implementations must return
/// suggested changes separately from the original text and must never modify
/// recognized text automatically; the user accepts/rejects each suggestion.
/// </summary>
public interface ISuggestionCorrector
{
    /// <summary>Returns (original, suggestion) pairs; the original is never altered.</summary>
    IReadOnlyList<(string Original, string Suggestion)> Suggest(string originalText);
}

/// <summary>Placeholder used until a correction engine is integrated and verified.</summary>
public sealed class UnavailableSuggestionCorrector : ISuggestionCorrector
{
    public IReadOnlyList<(string Original, string Suggestion)> Suggest(string originalText) =>
        throw new InvalidOperationException("Local text correction is not integrated in this build (see Model Manager → Engines). Recognized text is never rewritten automatically.");
}
