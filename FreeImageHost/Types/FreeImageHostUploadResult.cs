namespace MusicBeePlugin.FreeImageHost.Types;

using System;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public sealed class FreeImageHostUploadResult
{
    [JsonProperty("status_code")]
    public int StatusCode { get; set; }

    [JsonProperty("success")]
    public SuccessDetail SuccessInfo { get; set; }

    [JsonProperty("error")]
    public ErrorDetail Error { get; set; }

    [JsonProperty("image")]
    public ImageUploadResult ImageInfo { get; set; }

    public string ErrorMessage => Error?.Message;

    public string DirectUrl => ImageInfo?.Url;

    public bool IsSuccess => StatusCode == 200 && !string.IsNullOrEmpty(DirectUrl);

    public bool IsAuthenticationFailure
    {
        get
        {
            if (StatusCode == 401 || StatusCode == 403)
            {
                return true;
            }

            var message = (ErrorMessage ?? string.Empty).ToLowerInvariant();
            // FreeImageHost reports this as "Invalid API v1 key."
            return message.IndexOf("api key", StringComparison.Ordinal) >= 0
                || message.IndexOf("api v1 key", StringComparison.Ordinal) >= 0
                || message.IndexOf("api v2 key", StringComparison.Ordinal) >= 0
                || message.IndexOf("invalid key", StringComparison.Ordinal) >= 0
                || message.IndexOf("apikey", StringComparison.Ordinal) >= 0;
        }
    }

    public bool IsRateLimit
    {
        get
        {
            if (StatusCode == 429)
            {
                return true;
            }

            var message = ErrorMessage ?? string.Empty;
            return message.IndexOf("rate limit", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("too many requests", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    public static FreeImageHostUploadResult Failed(int statusCode, string message)
    {
        return new FreeImageHostUploadResult
        {
            StatusCode = statusCode,
            Error = string.IsNullOrWhiteSpace(message)
                ? null
                : new ErrorDetail { Message = Trim(message), Code = statusCode },
        };
    }

    public static FreeImageHostUploadResult FromHttp(
        int httpStatus,
        string content,
        string transportError
    )
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return Failed(httpStatus, transportError ?? "No response from FreeImageHost");
        }

        try
        {
            if (JToken.Parse(content) is JObject obj)
            {
                return FromObject(obj, httpStatus, transportError);
            }
        }
        catch (JsonException)
        {
            // Fall through to the transport error. HTML and proxy pages are not upload results.
        }

        return Failed(
            httpStatus,
            transportError ?? "FreeImageHost returned an unreadable response"
        );
    }

    private static FreeImageHostUploadResult FromObject(
        JObject obj,
        int httpStatus,
        string transportError
    )
    {
        var statusCode = ReadStatusCode(obj["status_code"]);
        if (statusCode == 0)
        {
            statusCode = httpStatus;
        }

        var directUrl = ReadDirectUrl(obj["image"] as JObject);
        var errorMessage = ReadErrorMessage(obj);
        if (string.IsNullOrEmpty(errorMessage) && statusCode != 200)
        {
            errorMessage = obj.Value<string>("status_txt");
        }

        if (string.IsNullOrEmpty(errorMessage) && string.IsNullOrEmpty(directUrl))
        {
            errorMessage = transportError;
        }

        return new FreeImageHostUploadResult
        {
            StatusCode = statusCode,
            SuccessInfo = ReadDetail(obj["success"]),
            Error = string.IsNullOrWhiteSpace(errorMessage)
                ? null
                : new ErrorDetail
                {
                    Message = Trim(errorMessage),
                    Code = ReadStatusCode(obj["error"]?["code"]),
                },
            ImageInfo = string.IsNullOrEmpty(directUrl)
                ? null
                : new ImageUploadResult { Url = directUrl },
        };
    }

    private static SuccessDetail ReadDetail(JToken token)
    {
        if (!(token is JObject obj))
        {
            return null;
        }

        return new SuccessDetail
        {
            Message = obj.Value<string>("message"),
            Code = ReadStatusCode(obj["code"]),
        };
    }

    private static string ReadErrorMessage(JObject obj)
    {
        var error = obj["error"];
        if (error == null || error.Type == JTokenType.Null)
        {
            return null;
        }

        if (error.Type == JTokenType.String)
        {
            return error.Value<string>();
        }

        if (error is JObject errorObj)
        {
            return errorObj.Value<string>("message") ?? errorObj.Value<string>("error");
        }

        return null;
    }

    private static string ReadDirectUrl(JObject image)
    {
        if (image == null)
        {
            return null;
        }

        var direct = image.Value<string>("url");
        if (!string.IsNullOrEmpty(direct))
        {
            return direct;
        }

        direct = (image["image"] as JObject)?.Value<string>("url");
        if (!string.IsNullOrEmpty(direct))
        {
            return direct;
        }

        direct = image.Value<string>("display_url");
        if (!string.IsNullOrEmpty(direct))
        {
            return direct;
        }

        return (image["medium"] as JObject)?.Value<string>("url");
    }

    private static int ReadStatusCode(JToken token)
    {
        if (token == null || token.Type == JTokenType.Null)
        {
            return 0;
        }

        try
        {
            if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
            {
                return token.Value<int>();
            }

            if (
                token.Type == JTokenType.String
                && int.TryParse(
                    token.Value<string>(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var parsed
                )
            )
            {
                return parsed;
            }
        }
        catch (OverflowException)
        {
            return 0;
        }
        catch (FormatException)
        {
            return 0;
        }

        return 0;
    }

    private static string Trim(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        message = message.Trim();
        return message.Length <= 300 ? message : message.Substring(0, 300);
    }
}

public sealed class SuccessDetail
{
    [JsonProperty("message")]
    public string Message { get; set; }

    [JsonProperty("code")]
    public int Code { get; set; }
}

public sealed class ErrorDetail
{
    [JsonProperty("message")]
    public string Message { get; set; }

    [JsonProperty("code")]
    public int Code { get; set; }
}

public sealed class ImageUploadResult
{
    // Omitted some things we don't use. If you are interested in them, see https://freeimage.host/page/api

    [JsonProperty("url")]
    public string Url { get; set; }

    [JsonProperty("url_viewer")]
    public string UrlViewer { get; set; }

    [JsonProperty("image")]
    public ImageVariant Image { get; set; }

    [JsonProperty("thumb")]
    public ImageVariant Thumb { get; set; }

    [JsonProperty("medium")]
    public ImageVariant Medium { get; set; }
}

public sealed class ImageVariant
{
    [JsonProperty("url")]
    public string Url { get; set; }
}
