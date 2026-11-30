namespace CE.Platform.Common;

/// <summary>Eroare de business afișabilă utilizatorului (mesaj în română).</summary>
public class DomainException(string message) : Exception(message);

/// <summary>Una sau mai multe erori de validare ale unui obiect.</summary>
public sealed class ValidationException(IReadOnlyList<string> errors)
    : DomainException(string.Join(Environment.NewLine, errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>Obiectul a fost modificat de alt utilizator între citire și salvare (analog VERSTAMP din 1C).</summary>
public sealed class ConcurrencyException(string objectName)
    : DomainException($"{objectName} a fost modificat(ă) de alt utilizator. Redeschideți formularul și repetați modificarea.");

public sealed class AccessDeniedException(string permission)
    : DomainException($"Nu aveți dreptul: {Permissions.Describe(permission)}.");

public sealed class NotFoundException(string objectName)
    : DomainException($"{objectName} nu a fost găsit(ă).");
