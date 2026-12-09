using Microsoft.AspNetCore.Identity;

namespace CapyData.Models;

public class Capybara : IdentityUser<int>
{
    public string? Nickname { get; set; }
}
