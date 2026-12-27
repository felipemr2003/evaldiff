using System.Text.Json.Serialization;

namespace EvalDiff.Infrastructure.Providers.Bedrock;

internal sealed record BedrockConverseRequest(
    [property: JsonPropertyName("system")] IReadOnlyList<BedrockSystemBlock>? System,
    [property: JsonPropertyName("messages")] IReadOnlyList<BedrockMessage> Messages,
    [property: JsonPropertyName("inferenceConfig")] BedrockInferenceConfig InferenceConfig,
    [property: JsonPropertyName("guardrailConfig")] BedrockGuardrailConfig? GuardrailConfig = null);

internal sealed record BedrockSystemBlock(
    [property: JsonPropertyName("text")] string Text);

internal sealed record BedrockMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] IReadOnlyList<BedrockContentBlock> Content);

internal sealed record BedrockContentBlock(
    [property: JsonPropertyName("text")] string? Text);

internal sealed record BedrockInferenceConfig(
    [property: JsonPropertyName("temperature")] double Temperature);

internal sealed record BedrockGuardrailConfig(
    [property: JsonPropertyName("guardrailIdentifier")] string GuardrailIdentifier,
    [property: JsonPropertyName("guardrailVersion")] string GuardrailVersion);

internal sealed record BedrockConverseResponse(
    [property: JsonPropertyName("output")] BedrockOutput? Output,
    [property: JsonPropertyName("stopReason")] string? StopReason,
    [property: JsonPropertyName("usage")] BedrockUsage? Usage);

internal sealed record BedrockOutput(
    [property: JsonPropertyName("message")] BedrockMessage? Message);

internal sealed record BedrockUsage(
    [property: JsonPropertyName("inputTokens")] int InputTokens,
    [property: JsonPropertyName("outputTokens")] int OutputTokens);
