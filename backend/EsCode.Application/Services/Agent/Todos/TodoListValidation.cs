using EsCode.Domain.Entities;

namespace EsCode.Application.Services.Agent.Todos;

/// <summary>Outcome of <see cref="TodoListValidator.Validate"/>: the cleaned list, or the reason it was rejected.</summary>
public sealed record TodoListValidation(bool IsValid, IReadOnlyList<TodoItem> Items, string? Error);
