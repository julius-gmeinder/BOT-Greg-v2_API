using BOT_Greg_v2_API.Models.Dtos;
using BOT_Greg_v2_API.Services.Logging;
using Microsoft.AspNetCore.Mvc;

namespace BOT_Greg_v2_API.Controllers;

[Route("api/[controller]")]
[ApiController]
public class LogsController : ControllerBase
{
    private readonly LogQueue _queue;

    public LogsController(LogQueue queue)
    {
        _queue = queue;
    }

    // logs of the bot and the web app, they are saved shortly after
    [HttpPost("")]
    public IActionResult AddLogs([FromBody] LogsAddDto logsDto)
    {
        foreach (var log in logsDto.Logs)
            _queue.Add(log.Timestamp!.Value.UtcDateTime, logsDto.Source!.Value, log.Severity!.Value, log.Category, log.Tags, log.Message, log.Exception, log.GuildDiscordId);

        return Accepted();
    }
}
