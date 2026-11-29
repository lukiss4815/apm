using System.Globalization;
using Apm.Domain;
using Microsoft.AspNetCore.Routing.Matching;

namespace Apm.Api.Routing;

/// <summary>
/// Route constraint <c>{fqcn:fqcn}</c>: the value must match <see cref="ModuleFqcn.Pattern"/>. A malformed FQCN does not
/// match the route and therefore gives 404, not 400 (api.md §3).
/// </summary>
/// <remarks>
/// <see cref="IParameterLiteralNodeMatchingPolicy"/> lets the routing DFA exclude literal segments that can never be an
/// FQCN (e.g. <c>import</c>) when it is built. Without it, <c>PATCH /modules/import</c> would select the PATCH
/// <c>{fqcn}</c> candidate, fail the constraint and answer 404 instead of 405 for the known path <c>/modules/import</c>.
/// </remarks>
public sealed class FqcnRouteConstraint : IRouteConstraint, IParameterLiteralNodeMatchingPolicy
{
    public const string Name = "fqcn";

    public bool Match(HttpContext? httpContext, IRouter? route, string routeKey, RouteValueDictionary values, RouteDirection routeDirection)
        => values.TryGetValue(routeKey, out var value) && ModuleFqcn.IsValid(Convert.ToString(value, CultureInfo.InvariantCulture));

    public bool MatchesLiteral(string parameterName, string literal) => ModuleFqcn.IsValid(literal);
}
