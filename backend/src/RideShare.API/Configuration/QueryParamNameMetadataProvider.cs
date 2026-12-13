using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using RideShare.Application.Common;

namespace RideShare.API.Configuration;

/// <summary>
/// Maps <see cref="QueryParamNameAttribute"/> on strongly-typed query DTO properties
/// to explicit ASP.NET Core model-binding and OpenAPI parameter names.
/// </summary>
public sealed class QueryParamNameMetadataProvider : IBindingMetadataProvider
{
    /// <inheritdoc />
    public void CreateBindingMetadata(BindingMetadataProviderContext context)
    {
        if (context.Key.MetadataKind != ModelMetadataKind.Property)
        {
            return;
        }

        var attr = context.PropertyAttributes?.OfType<QueryParamNameAttribute>().FirstOrDefault();
        if (attr != null && !string.IsNullOrWhiteSpace(attr.Name))
        {
            context.BindingMetadata.BinderModelName = attr.Name;
        }
    }
}