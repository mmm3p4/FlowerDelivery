
using FlowerDelivery.Domain.Entities;
using FlowerDelivery.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace FlowerDelivery.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DeliveriesController(ApplicationDbContext context) : ControllerBase
{
    private readonly ApplicationDbContext _context = context;

    private int GetCurrentUserId() =>
        int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");

    private bool IsAdmin() => User.IsInRole("Admin");

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<IEnumerable<Delivery>>> GetAllDeliveries()
    {
        var deliveries = await _context.Deliveries
            .Include(d => d.Order)
            .Include(d => d.Courier)
            .ToListAsync();

        return Ok(deliveries);
    }

    [HttpGet("free-couriers")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetFreeCouriers()
    {
        var couriers = await _context.Couriers
            .AsNoTracking()
            .Where(c => c.Status == CourierStatus.Free)
            .OrderBy(c => c.LastName)
            .ThenBy(c => c.FirstName)
            .Select(c => new
            {
                id = c.Id,
                firstName = c.FirstName,
                lastName = c.LastName,
                middleName = c.MiddleName,
                phone = c.Phone
            })
            .ToListAsync();

        return Ok(couriers);
    }

    [HttpGet("my")]
    [Authorize(Roles = "Courier")]
    public async Task<ActionResult<List<Delivery>>> GetMyDeliveries()
    {
        var courierId = GetCurrentUserId();

        var deliveries = await _context.Deliveries
            .Where(d => d.CourierId == courierId)
            .Include(d => d.Order)
            .OrderByDescending(d => d.DeliveryTime)
            .ToListAsync();

        return Ok(deliveries);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<Delivery>> GetDelivery(int id)
    {
        var delivery = await _context.Deliveries
            .Include(d => d.Order)
            .Include(d => d.Courier)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (delivery == null)
        {
            return NotFound(new { message = "Доставка не найдена" });
        }

        if (!IsAdmin())
        {
            var userId = GetCurrentUserId();

            bool isAssignedCourier = delivery.CourierId == userId;
            bool isOrderClient = delivery.Order?.ClientId == userId;

            if (!isAssignedCourier && !isOrderClient)
            {
                return Forbid();
            }
        }

        return Ok(delivery);
    }

    [HttpPut("{id}/assign-courier")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> AssignCourier(
        int id,
        [FromBody] AssignCourierDto dto)
    {
        var delivery = await _context.Deliveries
            .Include(d => d.Order)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (delivery == null)
        {
            return NotFound(new { message = "Доставка не найдена" });
        }

        if (delivery.Order == null ||
            delivery.Order.Status != OrderStatus.ReadyForDelivery)
        {
            return BadRequest(new
            {
                message = "Курьера можно назначить только на подготовленный к доставке заказ"
            });
        }

        if (delivery.CourierId.HasValue)
        {
            return BadRequest(new
            {
                message = "На эту доставку уже назначен курьер"
            });
        }

        var courier = await _context.Couriers.FindAsync(dto.CourierId);

        if (courier == null)
        {
            return BadRequest(new { message = "Курьер не найден" });
        }

        if (courier.Status != CourierStatus.Free)
        {
            return BadRequest(new
            {
                message = "Курьер уже занят другой доставкой"
            });
        }

        delivery.CourierId = dto.CourierId;
        courier.Status = CourierStatus.Busy;
        delivery.Order.Status = OrderStatus.InDelivery;

        await _context.SaveChangesAsync();

        return Ok(new { message = "Курьер успешно назначен" });
    }

    [HttpPut("{id}/confirm")]
    [Authorize(Roles = "Courier")]
    public async Task<IActionResult> ConfirmDelivery(int id)
    {
        var delivery = await _context.Deliveries
            .Include(d => d.Order)
            .Include(d => d.Courier)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (delivery == null)
        {
            return NotFound(new { message = "Доставка не найдена" });
        }

        if (delivery.CourierId != GetCurrentUserId())
        {
            return Forbid();
        }

        if (delivery.Order == null ||
            delivery.Order.Status != OrderStatus.InDelivery)
        {
            return BadRequest(new
            {
                message = "Подтвердить можно только заказ, находящийся в доставке"
            });
        }

        delivery.Order.Status = OrderStatus.Delivered;

        if (delivery.Courier != null)
        {
            delivery.Courier.Status = CourierStatus.Free;
        }

        await _context.SaveChangesAsync();

        return Ok(new { message = "Доставка подтверждена" });
    }

    [HttpPut("{id}/return")]
    [Authorize(Roles = "Courier,Admin")]
    public async Task<IActionResult> ReturnDelivery(int id)
    {
        var delivery = await _context.Deliveries
            .Include(d => d.Order)
            .Include(d => d.Courier)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (delivery == null)
        {
            return NotFound(new { message = "Доставка не найдена" });
        }

        if (!IsAdmin() && delivery.CourierId != GetCurrentUserId())
        {
            return Forbid();
        }

        if (delivery.Order == null ||
            delivery.Order.Status != OrderStatus.InDelivery)
        {
            return BadRequest(new
            {
                message = "Вернуть можно только заказ, находящийся в доставке"
            });
        }

        delivery.Order.Status = OrderStatus.Returned;

        if (delivery.Courier != null)
        {
            delivery.Courier.Status = CourierStatus.Free;
        }

        await _context.SaveChangesAsync();

        return Ok(new { message = "Заказ возвращён" });
    }


    [HttpDelete("{id}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> DeleteDelivery(int id)
    {
        var delivery = await _context.Deliveries
            .Include(d => d.Order)
            .Include(d => d.Courier)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (delivery == null)
        {
            return NotFound(new { message = "Доставка не найдена" });
        }

        if (delivery.Order != null &&
            (delivery.Order.Status == OrderStatus.InDelivery ||
             delivery.Order.Status == OrderStatus.Delivered))
        {
            return BadRequest(new
            {
                message = "Нельзя удалить доставку, если заказ уже в пути или доставлен"
            });
        }

        if (delivery.Courier != null)
        {
            bool hasOtherActiveDelivery = await _context.Deliveries
                .AnyAsync(d =>
                    d.Id != id &&
                    d.CourierId == delivery.CourierId &&
                    d.Order.Status == OrderStatus.InDelivery);


            if (!hasOtherActiveDelivery)
            {
                delivery.Courier.Status = CourierStatus.Free;
            }
        }

        _context.Deliveries.Remove(delivery);

        await _context.SaveChangesAsync();

        return NoContent();
    }

}

public class AssignCourierDto
{
    public int CourierId { get; set; }
}
