namespace WebApplication1.DTOs.Responses;

public class ErrorResponseDto
{
    public string Message { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}