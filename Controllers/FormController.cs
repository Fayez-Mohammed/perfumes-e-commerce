
using Microsoft.AspNetCore.Mvc;
using WallsShop.DTO;
using WallsShop.Repository;

namespace WallsShop.Controllers;

[ApiController]
[Route("api/[controller]")]
public class FormController(FormRepository repo) : ControllerBase
{
    /// <summary>Submits a contact/feedback form.</summary>
    /// <param name="form">The form data to submit.</param>
    /// <returns>A success message when the form is saved, otherwise a failure message.</returns>
    [HttpPost("add-form")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create([FromBody] FormDto form)
    {
        var isSuccess = await repo.CreateForm(form);

        if (isSuccess)
        {
            return Ok(new { message = "Form submitted successfully." });
        }

        return BadRequest(new { message = "Failed to submit form. Please try again later." });
    }
}