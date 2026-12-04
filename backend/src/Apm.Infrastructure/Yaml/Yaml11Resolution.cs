using System.Text.RegularExpressions;

namespace Apm.Infrastructure.Yaml;

/// <summary>
/// The one classifier for how Ansible's loader (PyYAML, YAML 1.1 implicit resolvers) would read a scalar's text
/// (ansible-integration.md §5.2, D-17). ansible-core 2.22 re-resolves the value of every <c>!unsafe</c> scalar as if it
/// were plain – whatever its style (double-quoted, <c>|</c>, <c>|-</c>, <c>|+</c>) – so <c>!unsafe "0644"</c> is read as
/// the int 420 and <c>!unsafe "yes"</c> as <c>True</c>. A user string that would be read as another type is therefore
/// emitted double-quoted without the tag – only when it cannot contain a template marker (<see cref="IsTemplateFree"/>).
/// </summary>
internal static class Yaml11Resolution
{
    /// <summary>
    /// PyYAML's implicit resolvers (<c>yaml/resolver.py</c>). Order: bool, float, int, merge, null, timestamp, value.
    /// Each is anchored with <c>\A…\z</c>; Python's <c>$</c> (also before one trailing "\n") is emulated in
    /// <see cref="ResolvesAsNonString(string)"/>.
    /// </summary>
    private static readonly Regex[] NonStringResolvers =
    [
        new(@"\A(?:yes|Yes|YES|no|No|NO|true|True|TRUE|false|False|FALSE|on|On|ON|off|Off|OFF)\z", RegexOptions.CultureInvariant),
        new(@"\A(?:[-+]?(?:[0-9][0-9_]*)\.[0-9_]*(?:[eE][-+][0-9]+)?|\.[0-9][0-9_]*(?:[eE][-+][0-9]+)?|[-+]?[0-9][0-9_]*(?::[0-5]?[0-9])+\.[0-9_]*|[-+]?\.(?:inf|Inf|INF)|\.(?:nan|NaN|NAN))\z", RegexOptions.CultureInvariant),
        new(@"\A(?:[-+]?0b[0-1_]+|[-+]?0[0-7_]+|[-+]?(?:0|[1-9][0-9_]*)|[-+]?0x[0-9a-fA-F_]+|[-+]?[1-9][0-9_]*(?::[0-5]?[0-9])+)\z", RegexOptions.CultureInvariant),
        new(@"\A<<\z", RegexOptions.CultureInvariant),
        new(@"\A(?:~|null|Null|NULL)\z", RegexOptions.CultureInvariant),
        new(@"\A(?:[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]|[0-9][0-9][0-9][0-9]-[0-9][0-9]?-[0-9][0-9]?(?:[Tt]|[ \t]+)[0-9][0-9]?:[0-9][0-9]:[0-9][0-9](?:\.[0-9]*)?(?:[ \t]*(?:Z|[-+][0-9][0-9]?(?::[0-9][0-9])?))?)\z", RegexOptions.CultureInvariant),
        new(@"\A=\z", RegexOptions.CultureInvariant),
    ];

    /// <summary>Characters that can never form a Jinja marker (<c>{{</c>, <c>{%</c>, <c>{#</c>): letters, digits, space, tab, <c>._:+~&lt;=-</c>.</summary>
    private static readonly Regex TemplateFree = new(@"\A[A-Za-z0-9 \t._:+~<=-]*\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// <c>true</c> when PyYAML's implicit resolvers would read <paramref name="value"/> as a non-string: bool, null, int,
    /// float, timestamp, merge (<c>&lt;&lt;</c>) or value (<c>=</c>). Python semantics: the empty string is null, and
    /// <c>re.match</c> with <c>$</c> also matches before ONE trailing "\n" (<c>"yes\n"</c> is still a bool candidate,
    /// <c>"yes\n\n"</c> is a string).
    /// </summary>
    public static bool ResolvesAsNonString(string value)
    {
        if (value.Length == 0)
        {
            return true;
        }

        if (Matches(value))
        {
            return true;
        }

        return value[^1] == '\n' && value.Length > 1 && Matches(value[..^1]);
    }

    /// <summary>
    /// <c>true</c> when the value, without one trailing "\n", consists only of <c>[A-Za-z0-9 \t._:+~&lt;=-]</c>: such text
    /// contains no <c>{</c>, <c>}</c>, <c>%</c> or <c>#</c>, so it can never be a template (the empty string qualifies).
    /// </summary>
    public static bool IsTemplateFree(string value)
    {
        var text = value.Length > 0 && value[^1] == '\n' ? value[..^1] : value;
        return TemplateFree.IsMatch(text);
    }

    /// <summary>
    /// D-17: a user string is emitted double-quoted without <c>!unsafe</c> only when it is template-free (checked first)
    /// and Ansible would otherwise read it as a non-string; every other user string keeps <c>!unsafe</c>.
    /// </summary>
    public static bool EmitsWithoutUnsafe(string value) => EmitsWithoutUnsafe(value, ResolvesAsNonString);

    /// <summary>The rule with the resolver as a parameter: lets tests prove the allow-list guard with any resolver.</summary>
    internal static bool EmitsWithoutUnsafe(string value, Func<string, bool> resolvesAsNonString) =>
        IsTemplateFree(value) && resolvesAsNonString(value);

    private static bool Matches(string text) => NonStringResolvers.Any(r => r.IsMatch(text));
}
