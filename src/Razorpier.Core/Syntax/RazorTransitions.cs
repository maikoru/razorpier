namespace Razorpier.Core.Syntax;

/// <summary>Classifies <c>@</c> characters the way Razor does, so every scanner agrees.</summary>
internal static class RazorTransitions
{
    public enum Kind
    {
        /// <summary>Not an <c>@</c>.</summary>
        None,

        /// <summary>An <c>@@</c> pair: both characters are literal text.</summary>
        Escape,

        /// <summary>A lone <c>@</c> between two letters or digits (an email): literal text.</summary>
        Text,

        /// <summary>An <c>@</c> that may start an expression.</summary>
        Transition,
    }

    /// <summary>Classifies the character at <paramref name="i"/>: <c>@@</c> first, then email text, else a transition.</summary>
    public static Kind Classify(string s, int i)
    {
        if (s[i] != '@')
        {
            return Kind.None;
        }

        if (i + 1 < s.Length && s[i + 1] == '@')
        {
            return Kind.Escape;
        }

        // Razor reads @ as email text only between two letters or digits (a@b); anything else after a letter or digit,
        // such as @(, @{, @* or @_x, still starts a Razor construct.
        return IsEmailAt(s, i) ? Kind.Text : Kind.Transition;
    }

    /// <summary>True when the <c>@</c> at <paramref name="i"/> sits between two letters or digits.</summary>
    public static bool IsEmailAt(string s, int i) =>
        i > 0
        && i + 1 < s.Length
        && char.IsLetterOrDigit(s[i - 1])
        && char.IsLetterOrDigit(s[i + 1]);
}
