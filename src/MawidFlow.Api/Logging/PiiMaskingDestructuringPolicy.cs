using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Serilog.Core;
using Serilog.Events;

namespace MawidFlow.Api.Logging;

internal static class PiiPropertyMasker
{
    public static bool TryMask(string propertyName, object? value, out string? masked)
    {
        if (propertyName.Contains("password", StringComparison.OrdinalIgnoreCase)
            || propertyName.Contains("token", StringComparison.OrdinalIgnoreCase)
            || propertyName.Contains("secret", StringComparison.OrdinalIgnoreCase))
        {
            masked = value is null ? null : "[REDACTED]";
            return true;
        }

        if (propertyName.Contains("phone", StringComparison.OrdinalIgnoreCase))
        {
            masked = PiiMasker.MaskPhone(value as string ?? value?.ToString());
            return true;
        }

        if (propertyName.Contains("email", StringComparison.OrdinalIgnoreCase))
        {
            masked = PiiMasker.MaskEmail(value as string ?? value?.ToString());
            return true;
        }

        masked = null;
        return false;
    }
}

public sealed class PiiMaskingDestructuringPolicy : IDestructuringPolicy
{
    public bool TryDestructure(
        object value,
        ILogEventPropertyValueFactory propertyValueFactory,
        [NotNullWhen(true)] out LogEventPropertyValue? result)
    {
        var type = value.GetType();
        if (type.IsPrimitive
            || type.IsEnum
            || value is string or decimal or DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan or Guid
            || value is System.Collections.IEnumerable)
        {
            result = null;
            return false;
        }

        var properties = new List<LogEventProperty>();
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || prop.GetIndexParameters().Length > 0)
            {
                continue;
            }

            object? propValue;
            try
            {
                propValue = prop.GetValue(value);
            }
            catch
            {
                continue;
            }

            var logValue = PiiPropertyMasker.TryMask(prop.Name, propValue, out var masked)
                ? new ScalarValue(masked)
                : propertyValueFactory.CreatePropertyValue(propValue, destructureObjects: true);

            properties.Add(new LogEventProperty(prop.Name, logValue));
        }

        result = new StructureValue(properties, type.Name);
        return true;
    }
}

public sealed class PiiMaskingEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        foreach (var (name, value) in logEvent.Properties.ToArray())
        {
            if (value is ScalarValue scalar
                && PiiPropertyMasker.TryMask(name, scalar.Value, out var masked))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, new ScalarValue(masked)));
            }
        }
    }
}
