using CapyData.Enums;
using System.ComponentModel.DataAnnotations;

namespace CapyData.Configuration;

public class DatabaseConfig
{
    [Required]
    public DatabaseProvider Provider { get; set; }
    [Required]
    public required string ConnectionString { get; set; }
}
