namespace HunterPie.Integrations.Poogie.Common.Models;

internal record PoogieResult<T>(
    T? Response,
    PoogieError? Error);
