using WebApplication1.DTOs.Requests;
using WebApplication1.DTOs.Responses;

namespace WebApplication1.Services;

public interface IAppointmentService
{
    Task<IEnumerable<AppointmentsListDto>> GetAllAppointmentsAsync(string? status, string? patientLastName);
    Task<AppointmentsDetailsDto?> GetAppointmentDetailsAsync(int id);
    Task<int> AddAppointmentAsync(CreateAppointmentRequestDto request);
    Task UpdateAppointmentAsync(int id, UpdateAppointmentRequestDto request);
    Task DeleteAppointmentAsync(int id);

}