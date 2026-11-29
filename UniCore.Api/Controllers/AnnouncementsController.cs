using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniCore.Api.Contracts.Communication;
using UniCore.Api.Extensions;
using UniCore.Application.Common.Pagination;
using UniCore.Application.Modules.Communication;
using UniCore.Domain.Modules.Communication;

namespace UniCore.Api.Controllers
{
    [ApiController]
    [Route("api/v1/announcements")]
    [Authorize]
    public sealed class AnnouncementsController : ControllerBase
    {
        // Permissions are checked inside the handler: Announcements.Publish (write, publish, archive, list own) with the right on
        // every target; Announcements.Read (the feed and one announcement). An announcement that is not the caller's to see is "not found".

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] SaveAnnouncementRequest request, [FromServices] AnnouncementHandler handler, CancellationToken cancellationToken)
            => (await handler.CreateAsync(request.Title, request.Body, ToTargets(request), this.GetRequestInfo(), cancellationToken)).ToActionResult(HttpContext);

        [HttpPut("{announcementId:guid}")]
        public async Task<IActionResult> Update(Guid announcementId, [FromBody] SaveAnnouncementRequest request, [FromServices] AnnouncementHandler handler, CancellationToken cancellationToken)
            => (await handler.UpdateAsync(announcementId, request.Title, request.Body, ToTargets(request), this.GetRequestInfo(), cancellationToken)).ToActionResult(HttpContext);

        [HttpPost("{announcementId:guid}/publish")]
        public async Task<IActionResult> Publish(Guid announcementId, [FromServices] AnnouncementHandler handler, CancellationToken cancellationToken)
            => (await handler.PublishAsync(announcementId, this.GetRequestInfo(), cancellationToken)).ToActionResult(HttpContext);

        [HttpPost("{announcementId:guid}/archive")]
        public async Task<IActionResult> Archive(Guid announcementId, [FromServices] AnnouncementHandler handler, CancellationToken cancellationToken)
            => (await handler.ArchiveAsync(announcementId, this.GetRequestInfo(), cancellationToken)).ToActionResult(HttpContext);

        // What the caller wrote, drafts included.
        [HttpGet("mine")]
        public async Task<IActionResult> ListMine([FromServices] AnnouncementHandler handler, CancellationToken cancellationToken, [FromQuery] int page = 1, [FromQuery] int pageSize = PaginationQuery.DefaultPageSize, [FromQuery] AnnouncementStatus? status = null)
            => (await handler.ListMineAsync(new PaginationQuery(page, pageSize), status, cancellationToken)).ToActionResult(HttpContext);

        // The published announcements that concern the caller.
        [HttpGet]
        public async Task<IActionResult> Feed([FromServices] AnnouncementHandler handler, CancellationToken cancellationToken, [FromQuery] int page = 1, [FromQuery] int pageSize = PaginationQuery.DefaultPageSize)
            => (await handler.FeedAsync(new PaginationQuery(page, pageSize), cancellationToken)).ToActionResult(HttpContext);

        [HttpGet("{announcementId:guid}")]
        public async Task<IActionResult> Get(Guid announcementId, [FromServices] AnnouncementHandler handler, CancellationToken cancellationToken)
            => (await handler.GetAsync(announcementId, cancellationToken)).ToActionResult(HttpContext);

        private static IReadOnlyList<TargetSpec>? ToTargets(SaveAnnouncementRequest request)
            => request.Targets?.Select(t => new TargetSpec(t.TargetType, t.TargetId)).ToList();
    }
}
