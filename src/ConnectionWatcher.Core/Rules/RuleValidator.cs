// Windows application support for rule validator.
using System.Net;
using ConnectionWatcher.Core.Models;

namespace ConnectionWatcher.Core.Rules;

public enum RuleValidationError
{
    NameRequired,
    InvalidRemoteIp,
    InvalidRemotePort,
    InvalidLocalPort,
    AtLeastOneConditionRequired,
    LocalListenerPortRequired,
    InvalidRepeatInterval,
}

/// <summary>
/// Validate user-entered rule fields before saving or matching a
/// rule.
/// </summary>
public static class RuleValidator
{
    /// <summary>
    /// Collect rule errors without modifying the rule or stopping at the first.
    /// Listener rules need a local port; other rules need at least one filter.
    /// Repeat intervals are validated only for popup actions.
    /// </summary>
    /// <returns>
    /// Errors in validation order, or an empty list when all checks pass.
    /// This does not verify whether a matching connection currently exists.
    /// </returns>
    public static IReadOnlyList<RuleValidationError> Validate(MonitoringRule rule)
    {
        List<RuleValidationError> errors = [];

        if (string.IsNullOrWhiteSpace(rule.Name))
        {
            errors.Add(RuleValidationError.NameRequired);
        }

        if (!string.IsNullOrWhiteSpace(rule.RemoteIp) && !IPAddress.TryParse(rule.RemoteIp, out _))
        {
            errors.Add(RuleValidationError.InvalidRemoteIp);
        }

        if (!rule.RemotePort.IsValid)
        {
            errors.Add(RuleValidationError.InvalidRemotePort);
        }

        if (!rule.LocalPort.IsValid)
        {
            errors.Add(RuleValidationError.InvalidLocalPort);
        }

        if (rule.Type == MonitoringRuleType.LocalListener)
        {
            if (rule.LocalPort.IsAny)
            {
                errors.Add(RuleValidationError.LocalListenerPortRequired);
            }
        }
        else if (
            string.IsNullOrWhiteSpace(rule.RemoteIp)
            && rule.RemotePort.IsAny
            && rule.LocalPort.IsAny
        )
        {
            errors.Add(RuleValidationError.AtLeastOneConditionRequired);
        }

        if (
            rule.Action == MatchAction.PopupAlert
            && rule.RepeatAlertMinutes is not (0 or 1 or 5 or 15)
        )
        {
            errors.Add(RuleValidationError.InvalidRepeatInterval);
        }

        return errors;
    }
}
