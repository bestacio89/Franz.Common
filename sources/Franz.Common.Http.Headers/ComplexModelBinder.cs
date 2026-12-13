using Franz.Common.Serialization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;

namespace Franz.Common.Http.Headers;

public class ComplexModelBinder : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ArgumentNullException.ThrowIfNull(bindingContext);

        var headerKey = bindingContext.ModelMetadata.ParameterName;
        if (string.IsNullOrEmpty(headerKey) ||
            !bindingContext.HttpContext.Request.Headers.TryGetValue(headerKey, out var headerValue) ||
            string.IsNullOrEmpty(headerValue.ToString()))
        {
            return Task.CompletedTask;
        }

        var serializer = bindingContext.HttpContext.RequestServices
            .GetRequiredService<IJsonSerializer>();

        var modelType = bindingContext.ModelMetadata.ModelType;
        var model = serializer.Deserialize(headerValue.ToString(), modelType);

        bindingContext.Result = ModelBindingResult.Success(model);

        return Task.CompletedTask;
    }
}
