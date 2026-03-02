using Brittany_Salon_Backend.Application.DTOs.Authentication;
using Brittany_Salon_Backend.Application.Services;
using Brittany_Salon_Backend.Application.Services.Interfaces;
using Brittany_Salon_Backend.Domain.Entities;
using Brittany_Salon_Backend.Infrastructure.Logging;
using Brittany_Salon_Backend.Infrastructure.Persistence;
using Brittany_Salon_Backend.Infrastructure.Services;
using Brittany_Salon_Backend.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using System;
using System.Threading.Tasks;
using Xunit;

namespace Brittany_Salon_Backend.Tests.Authentication
{
    public class AuthenticationTests
    {
        private static AppDbContext BuildDbContext()
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(databaseName: $"TestDb_{Guid.NewGuid()}")
                .ConfigureWarnings(w =>
                    w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            return new AppDbContext(options);
        }

        private static async Task SeedTestUserAsync(AppDbContext db)
        {
            var employee = new Employee
            {
                Id = 1,
                Name = "Test Employee",
                Email = "test@employee.com",
                Phone = "12345678",
                Password = BCrypt.Net.BCrypt.HashPassword("TestPassword123!"),
                Specialty = "Administración",
                IsActive = true,
                DateCreated = DateTime.Now
            };

            db.Employees.Add(employee);

            var client = new Clients
            {
                ClientId = 1,
                Name = "Test Client",
                Email = "test@client.com",
                Phone = "87654321",
                Password = BCrypt.Net.BCrypt.HashPassword("TestPassword123!"),
                PendingBalance = 0,
                IsActive = true,
                CreatedAt = DateTime.Now
            };

            db.Clients.Add(client);
            await db.SaveChangesAsync();
        }

        private static IOptions<JwtSettings> BuildJwtSettings()
        {
            var jwtSettings = new JwtSettings
            {
                SecretKey = "TestSecretKeyThatMustBeAtLeast32CharactersLong!@#$%",
                Issuer = "TestIssuer",
                Audience = "TestAudience",
                AccessTokenExpirationMinutes = 15,
                RefreshTokenExpirationDays = 7
            };

            return Options.Create(jwtSettings);
        }

        private class FakeDevLogger : IDevLogger
        {
            public bool IsEnabled => false;
            public void LogInfo(string message, params object[] args) { }
            public void LogWarning(string message, params object[] args) { }
            public void LogError(string message, Exception? exception = null, params object[] args) { }
            public void LogDebug(string message, params object[] args) { }
            public void LogValidation(string context, object? data) { }
        }

        private class FakeEmailService : IEmailService
        {
            public Task SendPasswordResetCodeAsync(string toEmail, string toName, string code) => Task.CompletedTask;
        }

        private class FakePasswordResetStore : IPasswordResetStore
        {
            public void SaveCode(string email, string code) { }
            public bool ValidateCode(string email, string code) => false;
            public void RemoveCode(string email) { }
        }

        [Fact]
        public async Task LoginAsync_WithValidEmployeeCredentials_ReturnsSuccessfulLogin()
        {
            var db = BuildDbContext();
            await SeedTestUserAsync(db);

            var logger = new FakeDevLogger();
            var jwtSettings = BuildJwtSettings();
            var tokenService = new TokenService(jwtSettings, logger);
            var emailService = new FakeEmailService();
            var passwordResetStore = new FakePasswordResetStore();
            var authService = new AuthenticationService(db, tokenService, logger, jwtSettings, emailService, passwordResetStore);

            var loginRequest = new LoginRequestDto
            {
                Email = "test@employee.com",
                Password = "TestPassword123!"
            };
            var result = await authService.LoginAsync(loginRequest);

            Assert.NotNull(result);
            Assert.Equal(1, result.UserId);
            Assert.Equal("Test Employee", result.Name);
            Assert.Equal("test@employee.com", result.Email);
            Assert.NotNull(result.AccessToken);
            Assert.NotNull(result.RefreshToken);
            Assert.True(result.AccessTokenExpirationDate > DateTime.UtcNow);
            Assert.True(result.RefreshTokenExpirationDate > DateTime.UtcNow);
        }

        [Fact]
        public async Task LoginAsync_WithValidClientCredentials_ReturnsSuccessfulLogin()
        {
            var db = BuildDbContext();
            await SeedTestUserAsync(db);

            var logger = new FakeDevLogger();
            var jwtSettings = BuildJwtSettings();
            var tokenService = new TokenService(jwtSettings, logger);
            var emailService = new FakeEmailService();
            var passwordResetStore = new FakePasswordResetStore();
            var authService = new AuthenticationService(db, tokenService, logger, jwtSettings, emailService, passwordResetStore);

            var loginRequest = new LoginRequestDto
            {
                Email = "test@client.com",
                Password = "TestPassword123!"
            };

            var result = await authService.LoginAsync(loginRequest);

            Assert.NotNull(result);
            Assert.Equal(1, result.UserId);
            Assert.Equal("Test Client", result.Name);
            Assert.Equal("test@client.com", result.Email);
            Assert.Equal("CLIENT", result.Role);
            Assert.NotNull(result.AccessToken);
            Assert.NotNull(result.RefreshToken);
            Assert.Equal(0, result.PendingBalance);
        }

        [Fact]
        public async Task LoginAsync_WithInvalidEmail_ThrowsInvalidOperationException()
        {
            var db = BuildDbContext();
            await SeedTestUserAsync(db);

            var logger = new FakeDevLogger();
            var jwtSettings = BuildJwtSettings();
            var tokenService = new TokenService(jwtSettings, logger);
            var emailService = new FakeEmailService();
            var passwordResetStore = new FakePasswordResetStore();
            var authService = new AuthenticationService(db, tokenService, logger, jwtSettings, emailService, passwordResetStore);

            var loginRequest = new LoginRequestDto
            {
                Email = "nonexistent@email.com",
                Password = "TestPassword123!"
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => authService.LoginAsync(loginRequest));
        }

        [Fact]
        public async Task LoginAsync_WithInvalidPassword_ThrowsInvalidOperationException()
        {
            var db = BuildDbContext();
            await SeedTestUserAsync(db);
            var logger = new FakeDevLogger();
            var jwtSettings = BuildJwtSettings();
            var tokenService = new TokenService(jwtSettings, logger);
            var emailService = new FakeEmailService();
            var passwordResetStore = new FakePasswordResetStore();
            var authService = new AuthenticationService(db, tokenService, logger, jwtSettings, emailService, passwordResetStore);

            var loginRequest = new LoginRequestDto
            {
                Email = "test@employee.com",
                Password = "WrongPassword"
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => authService.LoginAsync(loginRequest));
        }

        [Fact]
        public async Task LoginAsync_WithInactiveUser_ThrowsInvalidOperationException()
        {
            var db = BuildDbContext();
            var inactiveEmployee = new Employee
            {
                Id = 2,
                Name = "Inactive Employee",
                Email = "inactive@employee.com",
                Phone = "12345678",
                Password = BCrypt.Net.BCrypt.HashPassword("TestPassword123!"),
                Specialty = "Test",
                IsActive = false, 
                DateCreated = DateTime.Now
            };
            db.Employees.Add(inactiveEmployee);
            await db.SaveChangesAsync();
            var logger = new FakeDevLogger();
            var jwtSettings = BuildJwtSettings();
            var tokenService = new TokenService(jwtSettings, logger);
            var emailService = new FakeEmailService();
            var passwordResetStore = new FakePasswordResetStore();
            var authService = new AuthenticationService(db, tokenService, logger, jwtSettings, emailService, passwordResetStore);
            var loginRequest = new LoginRequestDto
            {
                Email = "inactive@employee.com",
                Password = "TestPassword123!"
            };
            await Assert.ThrowsAsync<InvalidOperationException>(() => authService.LoginAsync(loginRequest));
        }

        [Fact]
        public async Task RefreshTokenAsync_WithValidRefreshToken_ReturnsNewTokens()
        {
            var db = BuildDbContext();
            await SeedTestUserAsync(db);
            var logger = new FakeDevLogger();
            var jwtSettings = BuildJwtSettings();
            var tokenService = new TokenService(jwtSettings, logger);
            var emailService = new FakeEmailService();
            var passwordResetStore = new FakePasswordResetStore();
            var authService = new AuthenticationService(db, tokenService, logger, jwtSettings, emailService, passwordResetStore);
            var loginRequest = new LoginRequestDto
            {
                Email = "test@employee.com",
                Password = "TestPassword123!"
            };
            var loginResult = await authService.LoginAsync(loginRequest);
            var refreshRequest = new RefreshTokenRequestDto
            {
                RefreshToken = loginResult.RefreshToken
            };
            var result = await authService.RefreshTokenAsync(refreshRequest);
            Assert.NotNull(result);
            Assert.NotNull(result.AccessToken);
            Assert.NotNull(result.RefreshToken);
            Assert.True(result.AccessTokenExpirationDate > DateTime.UtcNow);
            Assert.True(result.RefreshTokenExpirationDate > DateTime.UtcNow);
            Assert.NotEqual(loginResult.RefreshToken, result.RefreshToken);
        }


    }
}

