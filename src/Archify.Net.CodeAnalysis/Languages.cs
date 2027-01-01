namespace Archify.Net.CodeAnalysis;

// PORT-048: upstream knows eight languages, the port adds csharp. Any other id is a language the facts file declares; its id is its
// display name, and it reads like Java: structural dependencies, no import-time claims. The schema's pattern keeps ids printable.
static class Languages
{
    public static bool IsDeclared(string? language) => language is not (null or "ts" or "py" or "java" or "kotlin" or "go" or "rust" or "c" or "cpp" or "csharp");

    // The name of a language whose dependency cycles are structural; null for the others (and for c/cpp, which have their own branch).
    public static string? StructuralName(string? language) => language switch
    {
        "java" => "Java", "kotlin" => "Kotlin", "rust" => "Rust", "csharp" => "C#", _ => IsDeclared(language) ? language : null,
    };
}
