using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniCore.Api.Contracts.Communication;
using UniCore.Api.Extensions;
using UniCore.Application.Common.Pagination;
using UniCore.Application.Modules.Communication;

namespace UniCore.Api.Controllers
{
    [ApiController]
    [Route("api/v1/messages/threads")]
    [Authorize]
    public sealed class MessageThreadsController : ControllerBase
    {
        // Permission checked inside the handler: Messages.Use. A conversation belongs to its people; anybody else gets "not found".

        [HttpPost]
        public async Task<IActionResult> Start([FromBody] StartThreadRequest request, [FromServices] MessagingHandler handler, CancellationToken cancellationToken)
            => (await handler.StartAsync(request.Subject, request.RecipientUserIds, request.Message, this.GetRequestInfo(), cancellationToken)).ToActionResult(HttpContext);

        [HttpGet]
        public async Task<IActionResult> List([FromServices] MessagingHandler handler, CancellationToken cancellationToken, [FromQuery] int page = 1, [FromQuery] int pageSize = PaginationQuery.DefaultPageSize)
            => (await handler.ListAsync(new PaginationQuery(page, pageSize), cancellationToken)).ToActionResult(HttpContext);

        // Opening a conversation marks it read. Newest messages first.
        [HttpGet("{threadId:guid}/messages")]
        public async Task<IActionResult> Open(Guid threadId, [FromServices] MessagingHandler handler, CancellationToken cancellationToken, [FromQuery] int page = 1, [FromQuery] int pageSize = PaginationQuery.DefaultPageSize)
            => (await handler.OpenAsync(threadId, new PaginationQuery(page, pageSize), cancellationToken)).ToActionResult(HttpContext);

        [HttpPost("{threadId:guid}/messages")]
        public async Task<IActionResult> Send(Guid threadId, [FromBody] SendMessageRequest request, [FromServices] MessagingHandler handler, CancellationToken cancellationToken)
            => (await handler.SendAsync(threadId, request.Body, cancellationToken)).ToActionResult(HttpContext);
    }
}
