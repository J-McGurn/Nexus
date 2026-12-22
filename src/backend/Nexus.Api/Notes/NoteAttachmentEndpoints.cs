using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Nexus.Api.Common;
using Nexus.Api.RateLimiting;
using Nexus.Application.Common;
using Nexus.Application.Notes;
using Nexus.Domain.Notes;

namespace Nexus.Api.Notes;

/// <summary>Upload, download and removal of a note's files, under <c>/notes/{id}/attachments</c>.</summary>
public static class NoteAttachmentEndpoints
{
    /// <summary>Room for the multipart boundaries and headers around a file.</summary>
    private const long MultipartOverhead = 64 * 1024;

    private const string FieldName = "file";

    public static void MapAttachmentEndpoints(this RouteGroupBuilder notes)
    {
        var limits = ((IEndpointRouteBuilder)notes).ServiceProvider.GetRequiredService<IOptions<NoteAttachmentOptions>>().Value;

        notes.MapPost("{id:guid}/attachments", UploadAsync)
            .WithName("AddNoteAttachment")
            .WithSummary("Adds one file, sent as multipart/form-data in the field \"file\".")
            // Applied before the body is read, so that an oversized upload is refused early.
            .WithMetadata(new RequestBodyLimit(Math.Max(limits.MaxFileBytes, limits.MaxImageBytes) + MultipartOverhead))
            .AddEndpointFilter<UploadRateLimitFilter>()
            .Produces<NoteAttachmentResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        notes.MapGet("{id:guid}/attachments/{attachmentId:guid}", DownloadAsync)
            .WithName("GetNoteAttachment")
            .WithSummary("The file. An image is sent to be shown, anything else to be saved.")
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        notes.MapDelete("{id:guid}/attachments/{attachmentId:guid}", DeleteAsync)
            .WithName("DeleteNoteAttachment")
            .WithSummary("Deletes the stored file.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> UploadAsync(
        Guid id,
        HttpRequest request,
        INoteAttachmentService service,
        IOptions<NoteAttachmentOptions> options,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var limit = Math.Max(options.Value.MaxFileBytes, options.Value.MaxImageBytes);
        string? fileName;
        byte[] data;
        try
        {
            if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
                || !type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
                || HeaderUtilities.RemoveQuotes(type.Boundary).ToString() is not { Length: > 0 and <= 200 } boundary)
            {
                return OneFile();
            }

            var reader = new MultipartReader(boundary, request.Body) { HeadersLengthLimit = 8 * 1024, BodyLengthLimit = null };
            var section = await reader.ReadNextSectionAsync(cancellationToken);
            if (section is null
                || !ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                || HeaderUtilities.RemoveQuotes(disposition.Name).ToString() != FieldName)
            {
                return OneFile();
            }

            fileName = disposition.FileNameStar.HasValue
                ? disposition.FileNameStar.ToString()
                : HeaderUtilities.RemoveQuotes(disposition.FileName).ToString();

            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await section.Body.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > limit)
                {
                    return TooLarge($"A file can be at most {limit / (1024 * 1024)} MB.");
                }

                buffer.Write(chunk, 0, read);
            }

            data = buffer.ToArray();
            if (await reader.ReadNextSectionAsync(cancellationToken) is not null)
            {
                return OneFile();
            }
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return TooLarge($"A file can be at most {limit / (1024 * 1024)} MB.");
        }
        catch (InvalidDataException)
        {
            return OneFile();
        }

        var result = await service.AddAsync(id, fileName, data, cancellationToken);
        switch (result)
        {
            case ServiceResult<NoteAttachmentModel>.Ok ok:
                NoteEndpoints.Logger(loggerFactory).LogInformation(
                    "Attachment {AttachmentId} of {SizeBytes} bytes added to note {NoteId}.", ok.Value.Id, ok.Value.SizeBytes, id);
                break;
            case ServiceResult<NoteAttachmentModel>.Conflict { Code: AttachmentRules.FileTooLargeCode } tooLarge:
                return TooLarge(tooLarge.Detail!);
        }

        return result.ToCreated(
            NoteAttachmentResponse.From, attachment => $"{ApiRoutes.V1}/notes/{id}/attachments/{attachment.Id}");
    }

    private static async Task<IResult> DownloadAsync(
        Guid id,
        Guid attachmentId,
        bool? download,
        INoteAttachmentService service,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var result = await service.GetAsync(id, attachmentId, cancellationToken);
        if (result is not ServiceResult<NoteAttachmentFile>.Ok ok)
        {
            return TypedResults.NotFound();
        }

        // The content came from a user. It is never sniffed into something else, and never runs as part of NEXUS.
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";

        var file = ok.Value;
        var inline = file.Kind == NoteAttachmentKind.Image && download != true;
        return TypedResults.File(file.Data, file.ContentType, inline ? null : file.FileName);
    }

    private static async Task<IResult> DeleteAsync(
        Guid id,
        Guid attachmentId,
        INoteAttachmentService service,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var result = await service.DeleteAsync(id, attachmentId, cancellationToken);
        if (result is ServiceResult.Ok)
        {
            NoteEndpoints.Logger(loggerFactory).LogInformation(
                "Attachment {AttachmentId} deleted from note {NoteId}.", attachmentId, id);
        }

        return result.ToNoContent();
    }

    private static IResult OneFile() =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>
        {
            [FieldName] = ["Send one file as multipart/form-data, in the field \"file\"."],
        });

    private static IResult TooLarge(string detail) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status413PayloadTooLarge,
            title: "The file is too large",
            detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = AttachmentRules.FileTooLargeCode });
}
