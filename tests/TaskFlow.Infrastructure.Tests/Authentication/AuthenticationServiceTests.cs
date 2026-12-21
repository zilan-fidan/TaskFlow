using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TaskFlow.Application.DTOs.Auth;
using TaskFlow.Application.Interfaces.Persistence;
using TaskFlow.Application.Interfaces.Security;
using TaskFlow.Application.Services;
using TaskFlow.Domain.Entities;
using TaskFlow.Infrastructure.Persistence;
using TaskFlow.Infrastructure.Persistence.Repositories;
using TaskFlow.Infrastructure.Security;

namespace TaskFlow.Infrastructure.Tests.Authentication;

public class AuthenticationServiceTests : SqliteDatabaseTestBase
{
    private const string ValidPassword = "uzun ve güvenli parola";
    private const string ValidEmail = "ayse@example.com";

    private readonly IdentityPasswordHasherService _hasher = new();

    /// <summary>EfUnitOfWork'ü sarar; SaveChangesAsync çağrı sayısını sayar veya hata fırlatır.</summary>
    private sealed class TrackingUnitOfWork(IUnitOfWork inner) : IUnitOfWork
    {
        public int SaveCount { get; private set; }
        public Exception? FailWith { get; init; }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return FailWith is null ? inner.SaveChangesAsync(cancellationToken) : throw FailWith;
        }
    }

    private sealed class ServiceScope : IAsyncDisposable
    {
        public required TaskFlowDbContext Context { get; init; }
        public required TrackingUnitOfWork UnitOfWork { get; init; }
        public required AuthenticationService Service { get; init; }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private ServiceScope CreateServiceScope(Exception? saveFailure = null)
    {
        var context = CreateContext();
        var unitOfWork = new TrackingUnitOfWork(new EfUnitOfWork(context)) { FailWith = saveFailure };
        var service = new AuthenticationService(new UserAccountRepository(context), unitOfWork, _hasher);
        return new ServiceScope { Context = context, UnitOfWork = unitOfWork, Service = service };
    }

    private static RegisterRequest Register(
        string displayName = "Ayşe",
        string email = ValidEmail,
        string password = ValidPassword) =>
        new() { DisplayName = displayName, Email = email, Password = password };

    private static LoginRequest Login(string email = ValidEmail, string password = ValidPassword) =>
        new() { Email = email, Password = password };

    private async Task<AuthenticatedUserDto> RegisterUserAsync(string email = ValidEmail, string password = ValidPassword)
    {
        await using var scope = CreateServiceScope();
        var result = await scope.Service.RegisterAsync(Register(email: email, password: password));
        Assert.True(result.IsSuccess);
        return result.User!;
    }

    // Register: success

    [Fact]
    public async Task RegisterAsync_WithValidInput_CreatesUserAndReturnsDto()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.RegisterAsync(Register(displayName: "  Ayşe Yılmaz "));

        // Assert
        Assert.Equal(AuthenticationStatus.Success, result.Status);
        Assert.True(result.IsSuccess);
        Assert.Null(result.ErrorMessage);
        Assert.NotNull(result.User);
        Assert.NotEqual(Guid.Empty, result.User.Id);
        Assert.Equal("Ayşe Yılmaz", result.User.DisplayName);
        Assert.Equal(ValidEmail, result.User.Email);
        Assert.Equal(1, scope.UnitOfWork.SaveCount);

        await using var verifyContext = CreateContext();
        var saved = await verifyContext.UserAccounts.SingleAsync();
        Assert.Equal(result.User.Id, saved.Id);
    }

    [Fact]
    public async Task RegisterAsync_StoresPasswordAsVerifiableHash()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        await scope.Service.RegisterAsync(Register());

        // Assert
        await using var verifyContext = CreateContext();
        var saved = await verifyContext.UserAccounts.SingleAsync();
        Assert.NotEqual(ValidPassword, saved.PasswordHash);
        Assert.DoesNotContain(ValidPassword, saved.PasswordHash);
        Assert.Equal(PasswordVerificationStatus.Success, _hasher.VerifyPassword(saved.PasswordHash, ValidPassword));
    }

    [Fact]
    public async Task RegisterAsync_NormalizesEmail()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.RegisterAsync(Register(email: "  Ayse@Example.COM "));

        // Assert
        Assert.Equal(ValidEmail, result.User!.Email);
        await using var verifyContext = CreateContext();
        Assert.Equal(ValidEmail, (await verifyContext.UserAccounts.SingleAsync()).Email);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(128)]
    public async Task RegisterAsync_WithPasswordAtLengthLimits_Succeeds(int length)
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.RegisterAsync(Register(password: new string('a', length)));

        // Assert
        Assert.Equal(AuthenticationStatus.Success, result.Status);
    }

    [Fact]
    public async Task RegisterAsync_WithLowercaseOnlyPassword_SucceedsWithoutCompositionRules()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.RegisterAsync(Register(password: "sadecekucukharfler"));

        // Assert
        Assert.Equal(AuthenticationStatus.Success, result.Status);
    }

    [Fact]
    public async Task RegisterAsync_CountsUnicodeCodePointsForPasswordLength()
    {
        // Arrange: 15 emoji = 15 kod noktası, 30 UTF-16 birimi.
        var password = string.Concat(Enumerable.Repeat("🔐", 15));
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.RegisterAsync(Register(password: password));

        // Assert
        Assert.Equal(AuthenticationStatus.Success, result.Status);
    }

    // Register: failures

    [Fact]
    public async Task RegisterAsync_WithExistingEmail_ReturnsEmailAlreadyExists()
    {
        // Arrange
        await RegisterUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.RegisterAsync(Register(displayName: "Başka", email: " AYSE@example.com "));

        // Assert
        Assert.Equal(AuthenticationStatus.EmailAlreadyExists, result.Status);
        Assert.Null(result.User);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        await using var verifyContext = CreateContext();
        Assert.Equal(1, await verifyContext.UserAccounts.CountAsync());
    }

    [Theory]
    [InlineData("", ValidEmail, ValidPassword)]
    [InlineData("   ", ValidEmail, ValidPassword)]
    [InlineData("Ayşe", "", ValidPassword)]
    [InlineData("Ayşe", "   ", ValidPassword)]
    [InlineData("Ayşe", "gecersiz", ValidPassword)]
    [InlineData("Ayşe", "ayse@", ValidPassword)]
    [InlineData("Ayşe", "Ayşe <ayse@example.com>", ValidPassword)]
    [InlineData("Ayşe", ValidEmail, "")]
    [InlineData("Ayşe", ValidEmail, "               ")]
    [InlineData("Ayşe", ValidEmail, "on dört karakt")]
    public async Task RegisterAsync_WithInvalidInput_ReturnsInvalidInputAndSavesNothing(
        string displayName,
        string email,
        string password)
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.RegisterAsync(Register(displayName, email, password));

        // Assert
        Assert.Equal(AuthenticationStatus.InvalidInput, result.Status);
        Assert.Null(result.User);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.UserAccounts.CountAsync());
    }

    [Fact]
    public async Task RegisterAsync_WithTooLongPassword_ReturnsInvalidInput()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.RegisterAsync(Register(password: new string('a', 129)));

        // Assert
        Assert.Equal(AuthenticationStatus.InvalidInput, result.Status);
    }

    [Fact]
    public async Task RegisterAsync_WithNullFields_ReturnsInvalidInput()
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.RegisterAsync(new RegisterRequest
        {
            DisplayName = "Ayşe",
            Email = ValidEmail,
            Password = null!
        });

        // Assert
        Assert.Equal(AuthenticationStatus.InvalidInput, result.Status);
    }

    [Fact]
    public async Task RegisterAsync_WhenSaveFails_PropagatesException()
    {
        // Arrange
        var failure = new InvalidOperationException("Veritabanı hatası");
        await using var scope = CreateServiceScope(saveFailure: failure);

        // Act
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => scope.Service.RegisterAsync(Register()));

        // Assert
        Assert.Same(failure, exception);
    }

    /// <summary>E-posta kontrolünü "bulunamadı" döndürerek iki eşzamanlı kaydın yarışını taklit eder.</summary>
    private sealed class StaleEmailLookupRepository(IUserAccountRepository inner) : IUserAccountRepository
    {
        public Task<UserAccount?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            inner.GetByIdAsync(userId, cancellationToken);

        public Task<UserAccount?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
            Task.FromResult<UserAccount?>(null);

        public Task AddAsync(UserAccount userAccount, CancellationToken cancellationToken = default) =>
            inner.AddAsync(userAccount, cancellationToken);
    }

    [Fact]
    public async Task RegisterAsync_WhenUniqueIndexRejectsRacingInsert_ReturnsEmailAlreadyExists()
    {
        // Arrange: aynı e-posta, kontrol yapıldıktan sonra başka bir işlem tarafından kaydedilmiş gibi.
        var existing = await RegisterUserAsync();
        AuthenticationResult result;

        // Act: başarısız kayıttan sonra kapsam yeniden kullanılmaz, hemen dispose edilir.
        await using (var context = CreateContext())
        {
            var service = new AuthenticationService(
                new StaleEmailLookupRepository(new UserAccountRepository(context)),
                new EfUnitOfWork(context),
                _hasher);

            result = await service.RegisterAsync(Register(displayName: "Diğer", email: " AYSE@example.com "));
        }

        // Assert
        Assert.Equal(AuthenticationStatus.EmailAlreadyExists, result.Status);
        Assert.Null(result.User);
        Assert.Equal(AuthenticationResult.EmailAlreadyExists().ErrorMessage, result.ErrorMessage);

        await using var verifyContext = CreateContext();
        var saved = await verifyContext.UserAccounts.SingleAsync();
        Assert.Equal(existing.Id, saved.Id);
        Assert.Equal("Ayşe", saved.DisplayName);
    }

    [Fact]
    public async Task RegisterAsync_WhenOtherDatabaseErrorOccurs_PropagatesException()
    {
        // Arrange: e-posta dışındaki bir kısıt ihlali (aynı birincil anahtar) DuplicateEmailException'a çevrilmez.
        await using var context = CreateContext();
        var failure = new DbUpdateException("Beklenmeyen veritabanı hatası");
        var service = new AuthenticationService(
            new UserAccountRepository(context),
            new TrackingUnitOfWork(new EfUnitOfWork(context)) { FailWith = failure },
            _hasher);

        // Act
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => service.RegisterAsync(Register()));

        // Assert
        Assert.Same(failure, exception);
    }

    [Fact]
    public async Task RegisterAsync_WithCanceledToken_ThrowsAndSavesNothing()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await using var scope = CreateServiceScope();

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Service.RegisterAsync(Register(), cancellation.Token));

        // Assert
        await using var verifyContext = CreateContext();
        Assert.Equal(0, await verifyContext.UserAccounts.CountAsync());
    }

    // Login

    [Fact]
    public async Task LoginAsync_WithCorrectCredentials_ReturnsUserWithoutSaving()
    {
        // Arrange
        var registered = await RegisterUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.LoginAsync(Login());

        // Assert
        Assert.Equal(AuthenticationStatus.Success, result.Status);
        Assert.Equal(registered, result.User);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task LoginAsync_WithDifferentEmailCasingAndWhitespace_Succeeds()
    {
        // Arrange
        await RegisterUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.LoginAsync(Login(email: "  AYSE@Example.com  "));

        // Assert
        Assert.Equal(AuthenticationStatus.Success, result.Status);
        Assert.Equal(ValidEmail, result.User!.Email);
    }

    [Fact]
    public async Task LoginAsync_WithWrongPassword_ReturnsInvalidCredentials()
    {
        // Arrange
        await RegisterUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.LoginAsync(Login(password: "yanlış ama uzun parola"));

        // Assert
        Assert.Equal(AuthenticationStatus.InvalidCredentials, result.Status);
        Assert.Null(result.User);
        Assert.Equal(0, scope.UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task LoginAsync_WithTrimmedPassword_ReturnsInvalidCredentials()
    {
        // Arrange
        const string password = "  boşluklarla başlayan parola  ";
        await RegisterUserAsync(password: password);
        await using var scope = CreateServiceScope();

        // Act
        var exact = await scope.Service.LoginAsync(Login(password: password));
        var trimmed = await scope.Service.LoginAsync(Login(password: password.Trim()));

        // Assert
        Assert.Equal(AuthenticationStatus.Success, exact.Status);
        Assert.Equal(AuthenticationStatus.InvalidCredentials, trimmed.Status);
    }

    [Fact]
    public async Task LoginAsync_UnknownUserAndWrongPassword_ReturnIdenticalResults()
    {
        // Arrange
        await RegisterUserAsync();
        await using var scope = CreateServiceScope();

        // Act
        var unknownUser = await scope.Service.LoginAsync(Login(email: "yok@example.com"));
        var wrongPassword = await scope.Service.LoginAsync(Login(password: "yanlış ama uzun parola"));

        // Assert
        Assert.Equal(AuthenticationStatus.InvalidCredentials, unknownUser.Status);
        Assert.Equal(wrongPassword.Status, unknownUser.Status);
        Assert.Equal(wrongPassword.ErrorMessage, unknownUser.ErrorMessage);
        Assert.Null(unknownUser.User);
    }

    [Theory]
    [InlineData("", ValidPassword)]
    [InlineData("   ", ValidPassword)]
    [InlineData(ValidEmail, "")]
    public async Task LoginAsync_WithEmptyFields_ReturnsInvalidInput(string email, string password)
    {
        // Arrange
        await using var scope = CreateServiceScope();

        // Act
        var result = await scope.Service.LoginAsync(Login(email, password));

        // Assert
        Assert.Equal(AuthenticationStatus.InvalidInput, result.Status);
        Assert.Null(result.User);
    }

    [Fact]
    public async Task LoginAsync_WithLegacyHash_RehashesAndSavesOnce()
    {
        // Arrange: 100.000 iterasyonlu eski bir IdentityV3 özeti doğrudan kaydedilir.
        var legacyHasher = new PasswordHasher<object>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
            IterationCount = 100_000
        }));
        var legacyHash = legacyHasher.HashPassword(new object(), ValidPassword);
        await using (var seedContext = CreateContext())
        {
            seedContext.UserAccounts.Add(new UserAccount("Ayşe", ValidEmail, legacyHash));
            await seedContext.SaveChangesAsync();
        }
        Assert.Equal(PasswordVerificationStatus.SuccessRehashNeeded, _hasher.VerifyPassword(legacyHash, ValidPassword));

        // Act
        AuthenticationResult result;
        int saveCount;
        await using (var scope = CreateServiceScope())
        {
            result = await scope.Service.LoginAsync(Login());
            saveCount = scope.UnitOfWork.SaveCount;
        }

        // Assert
        Assert.Equal(AuthenticationStatus.Success, result.Status);
        Assert.Equal(1, saveCount);

        await using var verifyContext = CreateContext();
        var newHash = (await verifyContext.UserAccounts.SingleAsync()).PasswordHash;
        Assert.NotEqual(legacyHash, newHash);
        Assert.Equal(PasswordVerificationStatus.Success, _hasher.VerifyPassword(newHash, ValidPassword));

        // Sonraki giriş artık yeniden hashleme gerektirmez.
        await using var nextScope = CreateServiceScope();
        var nextResult = await nextScope.Service.LoginAsync(Login());
        Assert.Equal(AuthenticationStatus.Success, nextResult.Status);
        Assert.Equal(0, nextScope.UnitOfWork.SaveCount);
    }

    [Fact]
    public async Task LoginAsync_WhenRehashSaveFails_PropagatesException()
    {
        // Arrange
        var legacyHasher = new PasswordHasher<object>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
            IterationCount = 100_000
        }));
        await using (var seedContext = CreateContext())
        {
            seedContext.UserAccounts.Add(new UserAccount("Ayşe", ValidEmail, legacyHasher.HashPassword(new object(), ValidPassword)));
            await seedContext.SaveChangesAsync();
        }
        await using var scope = CreateServiceScope(saveFailure: new InvalidOperationException("Veritabanı hatası"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Service.LoginAsync(Login()));
    }

    // No secrets in output

    [Fact]
    public async Task Results_AndRequestToString_DoNotContainPasswordOrHash()
    {
        // Arrange
        await using var scope = CreateServiceScope();
        var registerRequest = Register();
        var loginRequest = Login();

        // Act
        var registerResult = await scope.Service.RegisterAsync(registerRequest);
        var loginResult = await scope.Service.LoginAsync(loginRequest);
        var failedResult = await scope.Service.LoginAsync(Login(password: "yanlış ama uzun parola"));
        await using var verifyContext = CreateContext();
        var storedHash = (await verifyContext.UserAccounts.SingleAsync()).PasswordHash;

        // Assert
        string[] outputs =
        [
            registerRequest.ToString(),
            loginRequest.ToString(),
            registerResult.User!.ToString(),
            loginResult.User!.ToString(),
            failedResult.ErrorMessage!
        ];
        Assert.All(outputs, output =>
        {
            Assert.DoesNotContain(ValidPassword, output);
            Assert.DoesNotContain("yanlış ama uzun parola", output);
            Assert.DoesNotContain(storedHash, output);
        });
        Assert.DoesNotContain(
            typeof(AuthenticatedUserDto).GetProperties(),
            property => property.Name.Contains("Password", StringComparison.OrdinalIgnoreCase));
    }
}
