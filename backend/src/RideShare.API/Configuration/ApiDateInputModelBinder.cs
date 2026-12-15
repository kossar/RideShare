using Microsoft.AspNetCore.Mvc.ModelBinding;
using RideShare.Application.Common;

namespace RideShare.API.Configuration;

/// <summary>
/// Binds <see cref="ApiDateInput"/> query/route values while preserving explicit UTC offsets and date-only inputs.
/// </summary>
public sealed class ApiDateInputModelBinder : IModelBinder
{
    /// <inheritdoc />
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ArgumentNullException.ThrowIfNull(bindingContext);

        var valueProviderResult = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
        if (valueProviderResult == ValueProviderResult.None)
        {
            return Task.CompletedTask;
        }

        bindingContext.ModelState.SetModelValue(bindingContext.ModelName, valueProviderResult);

        var rawValue = valueProviderResult.FirstValue;
        var isNullable = Nullable.GetUnderlyingType(bindingContext.ModelType) != null;

        if (string.IsNullOrWhiteSpace(rawValue))
        {
            if (isNullable)
            {
                bindingContext.Result = ModelBindingResult.Success(null);
            }
            else
            {
                bindingContext.ModelState.AddModelError(bindingContext.ModelName, "Date/time value is required.");
            }

            return Task.CompletedTask;
        }

        if (!ApiDateInput.TryParse(rawValue, out var parsed, out var error))
        {
            bindingContext.ModelState.TryAddModelError(
                bindingContext.ModelName,
                error ?? "Invalid date/time format.");
            return Task.CompletedTask;
        }

        bindingContext.Result = ModelBindingResult.Success(parsed);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Provides <see cref="ApiDateInputModelBinder"/> for <see cref="ApiDateInput"/> and <see cref="Nullable{ApiDateInput}"/>.
/// </summary>
public sealed class ApiDateInputModelBinderProvider : IModelBinderProvider
{
    /// <inheritdoc />
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var modelType = context.Metadata.ModelType;
        if (modelType == typeof(ApiDateInput) || modelType == typeof(ApiDateInput?))
        {
            return new ApiDateInputModelBinder();
        }

        return null;
    }
}