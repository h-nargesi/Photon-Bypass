using System.Net.Mime;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using PhotonBypass.Domain;
using PhotonBypass.ErrorHandler;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Result;

namespace PhotonBypass.Test.Facts.BasicFunctions.Shared;

public class ExceptionHandlingMiddlewareTests
{
    private const string ErrorPr = "خطا";
    private const string ErrorEn = "Error Detail";
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly Mock<IServiceProvider> serviceProvider;

    public ExceptionHandlingMiddlewareTests()
    {
        var context = new Mock<IJobContext>();
        context.Setup(x => x.Username).Returns("User");

        serviceProvider = new Mock<IServiceProvider>();
        serviceProvider.Setup(x => x.GetService(typeof(IJobContext))).Returns(context.Object);
    }

    [Fact]
    public async Task Invoke_OK()
    {
        PrepareResponse(out var http, out var response, out _);

        var middle_ware = new ExceptionHandlingMiddleware(Request);
        await middle_ware.Invoke(http);

        response.StatusCode.Should().Be(StatusCodes.Status200OK);
        return;

        static Task Request(HttpContext http) => Task.CompletedTask;
    }

    [Fact]
    public async Task Invoke_EmptyException()
    {
        PrepareResponse(out var http, out var response, out var stream);

        var middle_ware = new ExceptionHandlingMiddleware(Request);
        await middle_ware.Invoke(http);

        AssertHttpResponse(response, StatusCodes.Status500InternalServerError);
        await AssertStream(stream, new ApiResult
        {
            Code = 500,
            Message = ExceptionHandlingMiddleware.ErrorMessage,
        });
        return;

        static Task Request(HttpContext http) => throw new Exception();
    }

    [Fact]
    public async Task Invoke_Exception()
    {
        PrepareResponse(out var http, out var response, out var stream);

        var middle_ware = new ExceptionHandlingMiddleware(Request);
        await middle_ware.Invoke(http);

        AssertHttpResponse(response, StatusCodes.Status500InternalServerError);
        await AssertStream(stream, new ApiResult
        {
            Code = 500,
            Message = ExceptionHandlingMiddleware.ErrorMessage,
        });
        return;

        static Task Request(HttpContext http) => throw new Exception("Error");
    }

    [Fact]
    public async Task Invoke_UserExceptionMessenger()
    {
        PrepareResponse(out var http, out var response, out var stream);

        var middle_ware = new ExceptionHandlingMiddleware(Request);
        await middle_ware.Invoke(http);

        AssertHttpResponse(response, StatusCodes.Status400BadRequest);
        await AssertStream(stream, new ApiResult
        {
            Code = 400,
            Message = ErrorPr,
        });
        return;

        static Task Request(HttpContext http) => throw new UserException(message: ErrorPr);
    }

    [Fact]
    public async Task Invoke_UserExceptionDetail()
    {
        PrepareResponse(out var http, out var response, out var stream);

        var middle_ware = new ExceptionHandlingMiddleware(Request);
        await middle_ware.Invoke(http);

        AssertHttpResponse(response, StatusCodes.Status400BadRequest);
        await AssertStream(stream, new ApiResult
        {
            Code = 400,
            Message = ExceptionHandlingMiddleware.ErrorMessage,
        });
        return;

        static Task Request(HttpContext http) => throw new UserException(detail: ErrorEn);
    }

    [Fact]
    public async Task Invoke_UserException()
    {
        PrepareResponse(out var http, out var response, out var stream);

        var middle_ware = new ExceptionHandlingMiddleware(Request);
        await middle_ware.Invoke(http);

        AssertHttpResponse(response, StatusCodes.Status400BadRequest);
        await AssertStream(stream, new ApiResult
        {
            Code = 400,
            Message = ErrorPr,
        });
        return;

        static Task Request(HttpContext http) => throw new UserException(ErrorPr, ErrorEn);
    }

    [Fact]
    public async Task Invoke_UserException_WithHttpCode()
    {
        PrepareResponse(out var http, out var response, out var stream);

        var middle_ware = new ExceptionHandlingMiddleware(Request);
        await middle_ware.Invoke(http);

        AssertHttpResponse(response, StatusCodes.Status403Forbidden);
        await AssertStream(stream, new ApiResult
        {
            Code = StatusCodes.Status403Forbidden,
            Message = ErrorPr,
        });
        return;

        static Task Request(HttpContext http) =>
            throw new UserException(ErrorPr, ErrorEn, StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task Invoke_RegisteredJsonOptions_IsHonored()
    {
        PrepareResponse(out var http, out var response, out var stream);

        var json_options = new JsonOptions
        {
            JsonSerializerOptions = { PropertyNamingPolicy = new UpperCaseNamingPolicy() },
        };
        serviceProvider.Setup(x => x.GetService(typeof(JsonOptions))).Returns(json_options);

        var middle_ware = new ExceptionHandlingMiddleware(Request);
        await middle_ware.Invoke(http);

        AssertHttpResponse(response, StatusCodes.Status400BadRequest);
        stream.Seek(0, SeekOrigin.Begin);
        var result_text = await new StreamReader(stream).ReadToEndAsync();
        result_text.Should().Contain("\"CODE\":400");
        result_text.Should().Contain("\"MESSAGE\":");
        return;

        static Task Request(HttpContext http) => throw new UserException(ErrorPr);
    }

    private sealed class UpperCaseNamingPolicy : JsonNamingPolicy
    {
        public override string ConvertName(string name) => name.ToUpperInvariant();
    }

    private static void AssertHttpResponse(HttpResponse response, int http_code)
    {
        response.StatusCode.Should().Be(http_code);
        response.ContentType.Should().Be(MediaTypeNames.Application.Json);
    }

    private static async Task AssertStream(MemoryStream stream, ApiResult api)
    {
        stream.Seek(0, SeekOrigin.Begin);
        var reader = new StreamReader(stream);
        var result_text = await reader.ReadToEndAsync();

        result_text.Should().Be(JsonSerializer.Serialize(api, SerializerOptions));
    }

    private void PrepareResponse(out HttpContext http, out HttpResponse response, out MemoryStream stream)
    {
        var http_context = new DefaultHttpContext();

        response = http_context.Response;
        stream = new MemoryStream();
        response.Body = stream;

        var http_mock = new Mock<HttpContext>();
        http_mock.Setup(x => x.Response).Returns(response);
        http_mock.Setup(x => x.RequestServices).Returns(serviceProvider.Object);

        http = http_mock.Object;
    }
}