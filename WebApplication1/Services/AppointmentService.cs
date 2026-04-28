using WebApplication1.DTOs.Responses;
using Microsoft.Data.SqlClient;
using WebApplication1.DTOs.Requests;

namespace WebApplication1.Services;

public class AppointmentService : IAppointmentService
{
    private readonly string _connectionString;
    
    public AppointmentService(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection");
    }
    
    public async Task<IEnumerable<AppointmentsListDto>> GetAllAppointmentsAsync(string? status, string? patientLastName)
    {
        var query = @"
        SELECT a.IdAppointment, a.AppointmentDate, a.Status, a.Reason, 
               p.FirstName + N' ' + p.LastName AS PatientFullName, p.Email AS PatientEmail
        FROM dbo.Appointments a
        JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
        WHERE (@Status IS NULL OR a.Status = @Status)
          AND (@PatientLastName IS NULL OR p.LastName = @PatientLastName)
        ORDER BY a.AppointmentDate;";

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
    
        await using var command = new SqlCommand(query, connection);
        command.Parameters.Add(new SqlParameter("@Status", System.Data.SqlDbType.NVarChar, 30) { Value = (object?)status ?? DBNull.Value });
        command.Parameters.Add(new SqlParameter("@PatientLastName", System.Data.SqlDbType.NVarChar, 80) { Value = (object?)patientLastName ?? DBNull.Value });
    
        var reader = await command.ExecuteReaderAsync();
        var appointments = new List<AppointmentsListDto>();
    
        while (await reader.ReadAsync())
        {
            appointments.Add(new AppointmentsListDto()
            {
                IdAppointment = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
                AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
                Status = reader.GetString(reader.GetOrdinal("Status")),
                Reason = reader.GetString(reader.GetOrdinal("Reason")),
                PatientFullName = reader.GetString(reader.GetOrdinal("PatientFullName")),
                PatientEmail = reader.GetString(reader.GetOrdinal("PatientEmail"))
            });
        }
    
        return appointments;
    }

    public async Task<AppointmentsDetailsDto?> GetAppointmentDetailsAsync(int id)
    {
        var query = @"
        SELECT 
            a.IdAppointment, a.AppointmentDate, a.Status, a.Reason, a.InternalNotes, a.CreatedAt, 
            p.FirstName + N' ' + p.LastName AS PatientFullName, p.Email AS PatientEmail, p.PhoneNumber AS PatientPhoneNumber, 
            d.FirstName + N' ' + d.LastName AS DoctorFullName, d.LicenseNumber AS DoctorLicenseNumber, 
            s.Name AS SpecializationName 
        FROM dbo.Appointments a 
        JOIN dbo.Patients p ON p.IdPatient = a.IdPatient 
        JOIN dbo.Doctors d ON d.IdDoctor = a.IdDoctor 
        JOIN dbo.Specializations s ON s.IdSpecialization = d.IdSpecialization 
        WHERE a.IdAppointment = @id;";
        
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        
        await using var command = new SqlCommand();
        command.Connection = connection;
        command.CommandText = query;
        
        command.Parameters.Add(new SqlParameter("@id", System.Data.SqlDbType.Int) { Value = id });
        
        var reader = await command.ExecuteReaderAsync();
        
        if (await reader.ReadAsync())
        {
            var appointment = new AppointmentsDetailsDto()
            {
                IdAppointment = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
                AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
                Status = reader.GetString(reader.GetOrdinal("Status")),
                Reason = reader.GetString(reader.GetOrdinal("Reason")),
                InternalNotes = reader.IsDBNull(reader.GetOrdinal("InternalNotes")) ? null : reader.GetString(reader.GetOrdinal("InternalNotes")),
                CreatedAt = reader.GetDateTime(reader.GetOrdinal("CreatedAt")),
                PatientFullName = reader.GetString(reader.GetOrdinal("PatientFullName")),
                PatientEmail = reader.GetString(reader.GetOrdinal("PatientEmail")),
                PatientPhoneNumber = reader.GetString(reader.GetOrdinal("PatientPhoneNumber")),
                DoctorFullName = reader.GetString(reader.GetOrdinal("DoctorFullName")),
                DoctorLicenseNumber = reader.GetString(reader.GetOrdinal("DoctorLicenseNumber")),
                SpecializationName = reader.GetString(reader.GetOrdinal("SpecializationName"))
            };
            return appointment;
        }
        return null;
    }

    public async Task<int> AddAppointmentAsync(CreateAppointmentRequestDto request)
    {
        if (request.AppointmentDate <= DateTime.Now)
            throw new ArgumentException("Termin wizyty zle");

        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 250)
            throw new ArgumentException("Opis wizyty zle");

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        if (!await IsPatientActiveAsync(connection, request.IdPatient))
            throw new ArgumentException("Pacjent zle");

        if (!await IsDoctorActiveAsync(connection, request.IdDoctor))
            throw new ArgumentException("Lekarz zle");

        if (await HasDoctorScheduleConflictAsync(connection, request.IdDoctor, request.AppointmentDate))
            throw new InvalidOperationException("Lekarz termin zle");

        var query = @"
            INSERT INTO dbo.Appointments (IdPatient, IdDoctor, AppointmentDate, Status, Reason)
            OUTPUT INSERTED.IdAppointment
            VALUES (@IdPatient, @IdDoctor, @AppointmentDate, N'Scheduled', @Reason);";

        await using var command = new SqlCommand(query, connection);
        command.Parameters.Add(new SqlParameter("@IdPatient", System.Data.SqlDbType.Int) { Value = request.IdPatient });
        command.Parameters.Add(new SqlParameter("@IdDoctor", System.Data.SqlDbType.Int) { Value = request.IdDoctor });
        command.Parameters.Add(new SqlParameter("@AppointmentDate", System.Data.SqlDbType.DateTime2) { Value = request.AppointmentDate });
        command.Parameters.Add(new SqlParameter("@Reason", System.Data.SqlDbType.NVarChar, 250) { Value = request.Reason });

        var newId = (int)await command.ExecuteScalarAsync()!;
        return newId;
    }

    public async Task UpdateAppointmentAsync(int id, UpdateAppointmentRequestDto request)
    {
       var validStatuses = new[] { "Scheduled", "Completed", "Cancelled" };
        if (!validStatuses.Contains(request.Status))
            throw new ArgumentException("Status zle. Dozwolone: Scheduled, Completed, Cancelled.");

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        var checkCurrentQuery = "SELECT Status, AppointmentDate FROM dbo.Appointments WHERE IdAppointment = @IdAppointment";
        await using var checkCommand = new SqlCommand(checkCurrentQuery, connection);
        checkCommand.Parameters.Add(new SqlParameter("@IdAppointment", System.Data.SqlDbType.Int) { Value = id });

        string currentStatus = null!;
        DateTime currentAppointmentDate = default;

        await using (var reader = await checkCommand.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync())
                throw new KeyNotFoundException("Nie znaleziono wizyty");

            currentStatus = reader.GetString(reader.GetOrdinal("Status"));
            currentAppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate"));
        }

        if (currentStatus == "Completed" && currentAppointmentDate != request.AppointmentDate)
            throw new InvalidOperationException("Wizyta już zakończona");

        if (!await IsPatientActiveAsync(connection, request.IdPatient))
            throw new ArgumentException("Pacjent zle");

        if (!await IsDoctorActiveAsync(connection, request.IdDoctor))
            throw new ArgumentException("Lekarz zle");

        if (currentAppointmentDate != request.AppointmentDate && await HasDoctorScheduleConflictAsync(connection, request.IdDoctor, request.AppointmentDate, id))
            throw new InvalidOperationException("Lekarz termin zle");

        var updateQuery = @"
            UPDATE dbo.Appointments
            SET IdPatient = @IdPatient, IdDoctor = @IdDoctor, AppointmentDate = @AppointmentDate, 
                Status = @Status, Reason = @Reason, InternalNotes = @InternalNotes
            WHERE IdAppointment = @IdAppointment;";

        await using var updateCommand = new SqlCommand(updateQuery, connection);
        updateCommand.Parameters.Add(new SqlParameter("@IdAppointment", System.Data.SqlDbType.Int) { Value = id });
        updateCommand.Parameters.Add(new SqlParameter("@IdPatient", System.Data.SqlDbType.Int) { Value = request.IdPatient });
        updateCommand.Parameters.Add(new SqlParameter("@IdDoctor", System.Data.SqlDbType.Int) { Value = request.IdDoctor });
        updateCommand.Parameters.Add(new SqlParameter("@AppointmentDate", System.Data.SqlDbType.DateTime2) { Value = request.AppointmentDate });
        updateCommand.Parameters.Add(new SqlParameter("@Status", System.Data.SqlDbType.NVarChar, 30) { Value = request.Status });
        updateCommand.Parameters.Add(new SqlParameter("@Reason", System.Data.SqlDbType.NVarChar, 250) { Value = request.Reason });
        updateCommand.Parameters.Add(new SqlParameter("@InternalNotes", System.Data.SqlDbType.NVarChar, 500) { Value = (object?)request.InternalNotes ?? DBNull.Value });

        await updateCommand.ExecuteNonQueryAsync();
    }

    public async Task DeleteAppointmentAsync(int id)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        var checkStatusQuery = "SELECT Status FROM dbo.Appointments WHERE IdAppointment = @IdAppointment;";
        await using var checkCommand = new SqlCommand(checkStatusQuery, connection);
        checkCommand.Parameters.Add(new SqlParameter("@IdAppointment", System.Data.SqlDbType.Int) { Value = id });

        var statusObj = await checkCommand.ExecuteScalarAsync();
        if (statusObj == null)
            throw new KeyNotFoundException("Nie znaleziono wizyty.");

        var status = (string)statusObj;
        if (status == "Completed")
            throw new InvalidOperationException("Nie można usunąć tej wizyty");

        var deleteQuery = "DELETE FROM dbo.Appointments WHERE IdAppointment = @IdAppointment;";
        await using var deleteCommand = new SqlCommand(deleteQuery, connection);
        deleteCommand.Parameters.Add(new SqlParameter("@IdAppointment", System.Data.SqlDbType.Int) { Value = id });

        await deleteCommand.ExecuteNonQueryAsync();
    }
    
    
    
    private async Task<bool> IsPatientActiveAsync(SqlConnection connection, int idPatient)
    {
        var query = "SELECT IsActive FROM dbo.Patients WHERE IdPatient = @IdPatient;";
        await using var command = new SqlCommand(query, connection);
        command.Parameters.Add(new SqlParameter("@IdPatient", System.Data.SqlDbType.Int) { Value = idPatient });
        var result = await command.ExecuteScalarAsync();
        return result != null && (bool)result;
    }

    private async Task<bool> IsDoctorActiveAsync(SqlConnection connection, int idDoctor)
    {
        var query = "SELECT IsActive FROM dbo.Doctors WHERE IdDoctor = @IdDoctor;";
        await using var command = new SqlCommand(query, connection);
        command.Parameters.Add(new SqlParameter("@IdDoctor", System.Data.SqlDbType.Int) { Value = idDoctor });
        var result = await command.ExecuteScalarAsync();
        return result != null && (bool)result;
    }

    private async Task<bool> HasDoctorScheduleConflictAsync(SqlConnection connection, int idDoctor, DateTime appointmentDate, int? excludeAppointmentId = null)
    {
        var query = @"
            SELECT COUNT(1) 
            FROM dbo.Appointments 
            WHERE IdDoctor = @IdDoctor 
              AND AppointmentDate = @AppointmentDate 
              AND Status != N'Cancelled' 
              AND (@ExcludeId IS NULL OR IdAppointment != @ExcludeId);";

        await using var command = new SqlCommand(query, connection);
        command.Parameters.Add(new SqlParameter("@IdDoctor", System.Data.SqlDbType.Int) { Value = idDoctor });
        command.Parameters.Add(new SqlParameter("@AppointmentDate", System.Data.SqlDbType.DateTime2) { Value = appointmentDate });
        command.Parameters.Add(new SqlParameter("@ExcludeId", System.Data.SqlDbType.Int) { Value = (object?)excludeAppointmentId ?? DBNull.Value });

        var count = (int)(await command.ExecuteScalarAsync() ?? 0);
        return count > 0;
    }
    
}