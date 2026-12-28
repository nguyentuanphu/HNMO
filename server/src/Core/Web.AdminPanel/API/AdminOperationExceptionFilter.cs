// <copyright file="AdminOperationExceptionFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

/// <summary>Translates operational exceptions on REST endpoints to structured HTTP error responses (§2.5).</summary>
public sealed class AdminOperationExceptionFilter : IExceptionFilter
{
    /// <inheritdoc />
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is AdminResourceNotFoundException notFound)
        {
            context.Result = new NotFoundObjectResult(new { error = notFound.Message, kind = "NotFound" });
            context.ExceptionHandled = true;
            return;
        }

        if (context.Exception is AdminOperationException opEx)
        {
            var statusCode = opEx.Kind switch
            {
                AdminOperationErrorKind.Forbidden => StatusCodes.Status403Forbidden,
                AdminOperationErrorKind.InvalidInput => StatusCodes.Status400BadRequest,
                AdminOperationErrorKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
                AdminOperationErrorKind.Conflict or AdminOperationErrorKind.Uncertain => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status409Conflict,
            };

            context.Result = new ObjectResult(new { error = opEx.Message, kind = opEx.Kind.ToString() })
            {
                StatusCode = statusCode,
            };
            context.ExceptionHandled = true;
        }
    }
}
