using System.ComponentModel.DataAnnotations;

namespace WallsShop.DTO;

public class ResendConfirmationEmailDto
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;
}
