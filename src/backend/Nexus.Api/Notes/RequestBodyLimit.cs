using Microsoft.AspNetCore.Http.Metadata;

namespace Nexus.Api.Notes;

/// <summary>Sets the largest request body of one endpoint. Routing applies it before the body is read.</summary>
internal sealed record RequestBodyLimit(long Bytes) : IRequestSizeLimitMetadata
{
    public long? MaxRequestBodySize => Bytes;
}
