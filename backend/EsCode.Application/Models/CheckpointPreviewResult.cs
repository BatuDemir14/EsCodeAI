using System.Text.Json.Serialization;

namespace EsCode.Application.Models;

public sealed record CheckpointPreviewResult(
    [property: JsonConverter(typeof(JsonStringEnumConverter<CheckpointOutcome>))] CheckpointOutcome Status,
    CheckpointPreview? Preview = null,
    string? Message = null);
