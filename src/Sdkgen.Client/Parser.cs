/*
 * SDKgen is a powerful code generator to automatically build client SDKs for your REST API.
 * For the current version and information visit <https://sdkgen.app>
 *
 * Copyright (c) Christoph Kappestein <christoph.kappestein@gmail.com>
 *
 * For the full copyright and license information, please view the LICENSE
 * file that was distributed with this source code.
 */

using System.Collections;
using System.Globalization;
using System.Text;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using RestSharp;
using Sdkgen.Client.Exception;

namespace Sdkgen.Client;

public class Parser
{
    private readonly string _baseUrl;

    public Parser(string baseUrl)
    {
        this._baseUrl = this.NormalizeBaseUrl(baseUrl);
    }

    public string Url(string path, IReadOnlyDictionary<string, object?> parameters)
    {
        return this._baseUrl + "/" + this.SubstituteParameters(path, parameters);
    }

    public void Query(RestRequest request, IReadOnlyDictionary<string, object?> parameters)
    {
        this.Query(request, parameters, new List<string>());
    }

    public void Query(RestRequest request, IReadOnlyDictionary<string, object?> parameters, List<string> structNames)
    {
        foreach (KeyValuePair<string, object?> entry in parameters)
        {
            if (entry.Value is null)
            {
                continue;
            }

            if (structNames.Contains(entry.Key))
            {
                Dictionary<string, object?> nestedProperties = new();
                var properties = entry.Value.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public);

                foreach (var propertyInfo in properties)
                {
                    var name = propertyInfo.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name;
                    var value = propertyInfo.GetValue(entry.Value, null);

                    if (name is null) {
                        continue;
                    }

                    nestedProperties.Add(name, value);
                }

                this.Query(request, nestedProperties);
            }
            else
            {
                request.AddParameter(entry.Key, this.ToString(entry.Value));
            }
        }
    }

    public T Parse<T>(string? payload)
    {
        try
        {
            if (payload == null)
            {
                throw new ParserException("The provided JSON data is invalid");
            }

            T? val = JsonSerializer.Deserialize<T>(payload);
            if (val == null)
            {
                throw new ParserException("The provided JSON data is invalid");
            }

            return val;
        }
        catch (JsonException e)
        {
            throw new ParserException("The provided JSON data is invalid: " + e.Message, e);
        }
    }

    private string SubstituteParameters(string path, IReadOnlyDictionary<string, object?> parameters)
    {
        string[] parts = path.Split("/");
        List<string> result = new List<string>();

        foreach (string part in parts)
        {
            if (String.IsNullOrEmpty(part))
            {
                continue;
            }

            string? name = null;
            if (part.StartsWith(":"))
            {
                name = part.Substring(1);
            }
            else if (part.StartsWith("$"))
            {
                int pos = part.IndexOf("<");
                name = pos != -1 ? part.Substring(1, pos - 1) : part.Substring(1);
            }
            else if (part.StartsWith("{") && part.EndsWith("}"))
            {
                name = part.Substring(1, part.Length - 2);
            }

            if (name != null && parameters.ContainsKey(name))
            {
                result.Add(this.EncodePathSegment(this.ToString(parameters[name])));
            }
            else
            {
                result.Add(part);
            }
        }

        return string.Join("/", result);
    }

    private string ToString(object? value)
    {
        if (value is null)
        {
            return "";
        }
        else if (value is string text)
        {
            return text;
        }
        else if (value is bool flag)
        {
            return flag ? "1" : "0";
        }
        else if (value is DateOnly date)
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        else if (value is DateTime dateTime)
        {
            // a value without time zone is treated as UTC since RFC 3339 requires an offset
            var zoned = dateTime.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dateTime, DateTimeKind.Utc) : dateTime;

            return zoned.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture);
        }
        else if (value is DateTimeOffset dateTimeOffset)
        {
            return dateTimeOffset.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture);
        }
        else if (value is TimeOnly time)
        {
            return time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        }
        else if (value is IFormattable number)
        {
            return number.ToString(null, CultureInfo.InvariantCulture);
        }
        else if (value is IEnumerable collection)
        {
            return String.Join(",", collection.Cast<object?>().Select(this.ToString));
        }
        else
        {
            return "";
        }
    }

    /// <summary>
    /// Percent encodes a value so that it is used as exactly one path segment
    /// </summary>
    private string EncodePathSegment(string value)
    {
        StringBuilder result = new StringBuilder();
        foreach (byte b in Encoding.UTF8.GetBytes(value))
        {
            char c = (char) b;
            if (char.IsAsciiLetterOrDigit(c) || "-._~!$&'()*+,;=:@".Contains(c))
            {
                result.Append(c);
            }
            else
            {
                result.Append('%').Append(b.ToString("X2"));
            }
        }

        return result.ToString();
    }

    private string NormalizeBaseUrl(string baseUrl) {
        if (baseUrl.EndsWith("/")) {
            baseUrl = baseUrl.Substring(0, baseUrl.Length - 1);
        }
        return baseUrl;
    }

}
