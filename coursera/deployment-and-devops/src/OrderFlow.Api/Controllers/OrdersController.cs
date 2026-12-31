using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderFlow.Api.Dtos;
using OrderFlow.Api.Models;
using OrderFlow.Api.Security;
using OrderFlow.Api.Services;

namespace OrderFlow.Api.Controllers;

[ApiController]
[Route("api/orders")]
[Authorize]
[Produces("application/json")]
public sealed class OrdersController : ControllerBase
{
    private readonly IOrderService _orderService;

    public OrdersController(IOrderService orderService)
    {
        _orderService = orderService;
    }

    /// <summary>Paged orders. Customers only see their own orders; staff can filter by status, customer and text.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<OrderSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<OrderSummaryDto>>> GetOrders(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] OrderStatus? status = null,
        [FromQuery] int? customerId = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        var query = new OrderQuery(page, pageSize, status, customerId, search);
        var result = await _orderService.GetOrdersAsync(query, User.ToCurrentUser(), cancellationToken).ConfigureAwait(false);
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(OrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderDetailDto>> GetOrder(int id, CancellationToken cancellationToken)
    {
        var order = await _orderService.GetOrderAsync(id, User.ToCurrentUser(), cancellationToken).ConfigureAwait(false);
        return Ok(order);
    }

    [HttpGet("stats")]
    [Authorize(Policy = "ManagerOrAdmin")]
    [ProducesResponseType(typeof(OrderStatsDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OrderStatsDto>> GetStats(CancellationToken cancellationToken)
    {
        var stats = await _orderService.GetStatsAsync(User.ToCurrentUser(), cancellationToken).ConfigureAwait(false);
        return Ok(stats);
    }

    [HttpPost]
    [ProducesResponseType(typeof(OrderDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<OrderDetailDto>> Create([FromBody] OrderCreateRequest request, CancellationToken cancellationToken)
    {
        var created = await _orderService.CreateAsync(request, User.ToCurrentUser(), cancellationToken).ConfigureAwait(false);
        return CreatedAtAction(nameof(GetOrder), new { id = created.Id }, created);
    }

    /// <summary>Replaces the lines of a draft order and recomputes its totals.</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(OrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrderDetailDto>> UpdateDraft(int id, [FromBody] OrderUpdateRequest request, CancellationToken cancellationToken)
    {
        var order = await _orderService.UpdateDraftAsync(id, request, User.ToCurrentUser(), cancellationToken).ConfigureAwait(false);
        return Ok(order);
    }

    [HttpPost("{id:int}/submit")]
    [ProducesResponseType(typeof(OrderDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OrderDetailDto>> Submit(int id, CancellationToken cancellationToken)
    {
        var order = await _orderService.SubmitAsync(id, User.ToCurrentUser(), cancellationToken).ConfigureAwait(false);
        return Ok(order);
    }

    /// <summary>Approves a submitted order and atomically reserves its stock.</summary>
    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = "ManagerOrAdmin")]
    [ProducesResponseType(typeof(OrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrderDetailDto>> Approve(int id, CancellationToken cancellationToken)
    {
        var order = await _orderService.ApproveAsync(id, User.ToCurrentUser(), cancellationToken).ConfigureAwait(false);
        return Ok(order);
    }

    [HttpPost("{id:int}/ship")]
    [Authorize(Policy = "ManagerOrAdmin")]
    [ProducesResponseType(typeof(OrderDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OrderDetailDto>> Ship(int id, CancellationToken cancellationToken)
    {
        var order = await _orderService.ShipAsync(id, User.ToCurrentUser(), cancellationToken).ConfigureAwait(false);
        return Ok(order);
    }

    [HttpPost("{id:int}/deliver")]
    [Authorize(Policy = "ManagerOrAdmin")]
    [ProducesResponseType(typeof(OrderDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OrderDetailDto>> Deliver(int id, CancellationToken cancellationToken)
    {
        var order = await _orderService.DeliverAsync(id, User.ToCurrentUser(), cancellationToken).ConfigureAwait(false);
        return Ok(order);
    }

    /// <summary>Cancels an order. Cancelling an approved order releases the stock it had reserved.</summary>
    [HttpPost("{id:int}/cancel")]
    [ProducesResponseType(typeof(OrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<OrderDetailDto>> Cancel(int id, CancellationToken cancellationToken)
    {
        var order = await _orderService.CancelAsync(id, User.ToCurrentUser(), cancellationToken).ConfigureAwait(false);
        return Ok(order);
    }
}
