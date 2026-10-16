using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Rooms;

/// <summary>Physical rooms (R-ROOM-01..05). There are no online rooms; rooms are deactivated, never deleted (A11).</summary>
[ApiController]
[Route("api/rooms")]
public sealed class RoomsController(SchedulingDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<RoomDto>> List(CancellationToken ct) =>
        await db.Rooms.AsNoTracking().OrderBy(r => r.Type).ThenBy(r => r.Code)
            .Select(r => new RoomDto(r.Id, r.Code, r.Type, r.IsActive))
            .ToListAsync(ct);

    [HttpPost]
    public async Task<RoomDto> Create(SaveRoomRequest request, CancellationToken ct)
    {
        var code = await ValidateCodeAsync(request.Code, null, ct);
        var room = new Room { Code = code, Type = request.Type };
        db.Rooms.Add(room);
        await db.SaveChangesAsync(ct);
        return new RoomDto(room.Id, room.Code, room.Type, room.IsActive);
    }

    [HttpPut("{id:int}")]
    public async Task<RoomDto> Update(int id, SaveRoomRequest request, CancellationToken ct)
    {
        var room = await db.Rooms.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw BusinessRuleException.NotFound("Room");
        room.Code = await ValidateCodeAsync(request.Code, id, ct);
        room.Type = request.Type;
        room.IsActive = request.IsActive ?? room.IsActive;
        await db.SaveChangesAsync(ct);
        return new RoomDto(room.Id, room.Code, room.Type, room.IsActive);
    }

    private async Task<string> ValidateCodeAsync(string? rawCode, int? exceptId, CancellationToken ct)
    {
        var code = Text.Required(rawCode, "Room code").ToUpperInvariant();
        if (await db.Rooms.AnyAsync(r => r.Code == code && r.Id != exceptId, ct))
        {
            throw BusinessRuleException.Conflict($"Room {code} already exists.");
        }

        return code;
    }
}

public sealed record RoomDto(int Id, string Code, RoomType Type, bool IsActive);

public sealed record SaveRoomRequest(string Code, RoomType Type, bool? IsActive);
