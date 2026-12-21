namespace TaskFlow.Application.DTOs.Auth;

public enum AuthenticationStatus
{
    Success = 0,
    InvalidInput = 1,
    EmailAlreadyExists = 2,
    InvalidCredentials = 3
}
