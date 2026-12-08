using Dapper;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Threading.Tasks;
using ViabilityIQ.Application.Dtos;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Application.Interfaces.IdentityInterfaces;
using ViabilityIQ.Shared.DataModels.SecurityDataModels;
using ViabilityIQ.Shared.SharedModels;


namespace ViabilityIQ.Application.ServicesMisc
{    
    /// Authentication service for handling user login, registration, and authorization
    /// Designed to work seamlessly with Blazor Server authentication
    
    public class AuthenticationService : IAuthenticationService
    {
        #region Private Fields

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly RoleManager<ApplicationRole> _roleManager;
        private readonly AuthenticationStateProvider _authenticationStateProvider;
        private readonly ILogger<AuthenticationService> _logger;
        private readonly HttpClient _httpClient;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IUserRepository _userRepository;  // ✅ Dapper-based repository      
        private readonly ITenantService _tenantService;
        private readonly IEmailReportingService _emailReportingService;
        private readonly IConfiguration _configuration;

        #endregion

        #region Constructor

       
        /// Initializes a new instance of the AuthenticationService
       
        public AuthenticationService(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            RoleManager<ApplicationRole> roleManager,
            AuthenticationStateProvider authenticationStateProvider,
            ILogger<AuthenticationService> logger,
            HttpClient httpClient,
            IHttpContextAccessor httpContextAccessor,
            IUserRepository userRepository,
            ITenantService tenantService,
            IEmailReportingService emailReportingService,
            IConfiguration configuration)
        {
            _userManager = userManager ?? throw new ArgumentNullException(nameof(userManager));
            _signInManager = signInManager ?? throw new ArgumentNullException(nameof(signInManager));
            _roleManager = roleManager ?? throw new ArgumentNullException(nameof(roleManager));
            _authenticationStateProvider = authenticationStateProvider ?? throw new ArgumentNullException(nameof(authenticationStateProvider));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
            _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));  // ✅ Inject the repository
            _tenantService = tenantService ?? throw new ArgumentNullException(nameof(tenantService));
            _emailReportingService = emailReportingService ?? throw new ArgumentNullException(nameof(emailReportingService));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        }

        #endregion

        #region Registration

       
        /// Registers a new user with the provided credentials
       
        /// <param name="request">Registration request containing user details</param>
        /// <returns>Authentication result with success status and messages</returns>
        public async Task<AuthResult> RegisterAsync(RegisterRequest request)
        {
            var result = new AuthResult();

            try
            {
                _logger.LogInformation("Registration attempt for email: {Email}", request?.Email);

                // Validate request
                if (request == null)
                {
                    result.Success = false;
                    result.Messages.Add("Registration request cannot be null");
                    return result;
                }

                // Check if user already exists
                var existingUser = await _userManager.FindByEmailAsync(request.Email);
                if (existingUser != null)
                {
                    if (!existingUser.EmailConfirmed)
                    {
                        var resent = await SendEmailConfirmationAsync(existingUser);
                        if (resent.Succeeded)
                        {
                            result.Success = true;
                            result.UserId = existingUser.Id;
                            result.Email = existingUser.Email ?? string.Empty;
                            result.FirstName = existingUser.FirstName ?? string.Empty;
                            result.Messages.Add("A new email confirmation link has been sent. Confirm your email before signing in.");
                            return result;
                        }

                        result.Messages.Add("This account exists but is not confirmed, and the confirmation email could not be sent. Please try again later or contact support.");
                        return result;
                    }

                    result.Success = false;
                    result.Messages.Add("Email is already registered");
                    _logger.LogWarning("Registration failed: Email already exists: {Email}", request.Email);
                    return result;
                }

                // Create new user
                var user = new ApplicationUser
                {
                    UserName = request.Email,
                    Email = request.Email,
                    FirstName = request.FirstName,
                    LastName = request.LastName,
                    PhoneNumber = request.PhoneNumber,
                    Department = request.Department,
                    JobTitle = request.JobTitle,
                    DateOfBirth = request.DateOfBirth ?? default,
                    Address = request.Address,
                    City = request.City,
                    Country = request.Country,
                    ProvinceId = request.ProvinceId,
                    BranchId = request.BranchId > 0 ? request.BranchId : null,
                    CreatedAt = DateTime.UtcNow,
                    IsActive = true,
                    EmailConfirmed = false,
                    EmailConfirmationRequired = true
                };

                // Create user with password
                var createResult = await _userManager.CreateAsync(user, request.Password);
                if (!createResult.Succeeded)
                {
                    result.Success = false;
                    result.Messages = createResult.Errors
                        .Select(e => e.Description)
                        .ToList();
                    _logger.LogError("User creation failed for email {Email}: {Errors}",
                        request.Email, string.Join(", ", result.Messages));
                    return result;
                }

                _logger.LogInformation("User created successfully: {Email}, UserId: {UserId}", request.Email, user.Id);

                // Assign default "User" role
                var roleAssignResult = await _userManager.AddToRoleAsync(user, "User");
                if (!roleAssignResult.Succeeded)
                {
                    await _userManager.DeleteAsync(user);
                    result.Success = false;
                    result.Messages.Add("Failed to assign user role");
                    _logger.LogError("Failed to assign User role to: {Email}", request.Email);
                    return result;
                }

                var tenantResult = await _tenantService.ProvisionTenantAsync(
                    new TenantProvisioningRequest
                    {
                        UserId = user.Id,
                        FirstName = request.FirstName,
                        LastName = request.LastName,
                        PlanCode = request.PlanCode,
                        OrganisationName = request.OrganisationName,
                        RequestedSeats = request.RequestedSeats,
                        CompanyCustomerCode = request.CompanyCustomerCode,
                        CompanyRegistrationNumber = request.CompanyRegistrationNumber,
                        CompanyContactPerson = request.CompanyContactPerson,
                        CompanyEmail = request.CompanyEmail,
                        CompanyTelephone = request.CompanyTelephone,
                        CompanyMobile = request.CompanyMobile,
                        CompanyWebsite = request.CompanyWebsite,
                        CompanyStreetAddress = request.CompanyStreetAddress,
                        CompanySuburb = request.CompanySuburb,
                        CompanyCityTown = request.CompanyCityTown,
                        CompanyPostalCode = request.CompanyPostalCode,
                        CompanyCountry = request.CompanyCountry,
                        InitialRegionName = request.InitialRegionName,
                        InitialSiteName = request.InitialSiteName
                    });

                if (!tenantResult.Success)
                {
                    var deleteResult = await _userManager.DeleteAsync(user);
                    if (!deleteResult.Succeeded)
                    {
                        _logger.LogCritical(
                            "Tenant provisioning failed and user {UserId} could not be rolled back: {Errors}",
                            user.Id,
                            string.Join(", ", deleteResult.Errors.Select(error => error.Description)));
                    }

                    result.Success = false;
                    result.Messages.Add(tenantResult.ErrorMessage);
                    return result;
                }

                user.ProvinceId = tenantResult.RegionId;
                user.BranchId = tenantResult.SiteId;
                var userContextUpdate = await _userManager.UpdateAsync(user);
                if (!userContextUpdate.Succeeded)
                {
                    _logger.LogWarning(
                        "User {UserId} was provisioned but legacy Region/Site profile fields could not be synchronized: {Errors}",
                        user.Id,
                        string.Join(", ", userContextUpdate.Errors.Select(error => error.Description)));
                }

                result.Success = true;
                result.UserId = user.Id;  // ✅ Direct assignment (user.Id is long)
                result.TenantId = tenantResult.TenantId;
                result.Email = user.Email ?? string.Empty;
                result.FirstName = user.FirstName ?? string.Empty;
                var confirmationDelivery = await SendEmailConfirmationAsync(user);
                if (!confirmationDelivery.Succeeded)
                {
                    result.Success = false;
                    result.Messages.Add("Your workspace was created, but the confirmation email could not be delivered. Submit the registration form again with the same email address to retry, or contact support.");
                    return result;
                }

                result.Messages.Add("Your workspace has been created. Confirm your email address before signing in.");

                _logger.LogInformation("Registration successful for email: {Email}", request.Email);
                return result;
            }

            catch (Exception ex)
            {
                result.Success = false;
                result.Messages.Add($"Registration error: {ex.Message}");
                _logger.LogError(ex, "Exception during registration for email: {Email}", request?.Email);
                return result;
            }
        }

        private async Task<EmailDeliveryResult> SendEmailConfirmationAsync(ApplicationUser user)
        {
            var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
            var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
            var baseUrl = _configuration["EmailSettings:PublicBaseUrl"]?.TrimEnd('/');
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                _logger.LogError("EmailSettings:PublicBaseUrl is not configured; confirmation email was not sent.");
                return new(false, Guid.NewGuid().ToString("N"), "Configuration", "The public application URL is not configured.");
            }

            var confirmationUrl = QueryHelpers.AddQueryString(
                $"{baseUrl}/identity/confirm-email",
                new Dictionary<string, string?>
                {
                    ["userId"] = user.Id.ToString(),
                    ["code"] = encodedToken
                });
            var name = WebUtility.HtmlEncode($"{user.FirstName} {user.LastName}".Trim());
            var safeUrl = WebUtility.HtmlEncode(confirmationUrl);

            return await _emailReportingService.SendReportAsync(
                new EmailReportRequest
                {
                    RecipientAddress = user.Email ?? string.Empty,
                    SubjectTitle = "Confirm your ViabilityIQ email address",
                    SenderProfile = EmailSenderProfile.Admin,
                    MessageBodyText = $"""
                        <p>Hello {name},</p>
                        <p>Please confirm your email address to activate your ViabilityIQ account.</p>
                        <p><a href="{safeUrl}">Confirm email address</a></p>
                        <p>If you did not create this account, you can ignore this message.</p>
                        """
                });
        }

        #endregion

        public async Task<AuthResult> UpdateProfileAsync(
            ClaimsPrincipal principal,
            RegisterRequest request)
        {
            ArgumentNullException.ThrowIfNull(principal);
            ArgumentNullException.ThrowIfNull(request);

            var result = new AuthResult();
            try
            {
                var userIdValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!long.TryParse(userIdValue, out var userId) || userId <= 0)
                {
                    result.Messages.Add("Your authenticated user profile could not be resolved.");
                    return result;
                }

                var user = await _userManager.FindByIdAsync(userId.ToString());
                if (user is null || !user.IsActive)
                {
                    result.Messages.Add("Your active user profile could not be found.");
                    return result;
                }

                user.FirstName = request.FirstName.Trim();
                user.LastName = request.LastName.Trim();
                user.PhoneNumber = request.PhoneNumber?.Trim();
                user.Department = request.Department?.Trim() ?? string.Empty;
                user.JobTitle = request.JobTitle?.Trim() ?? string.Empty;
                user.Address = request.Address?.Trim();
                user.City = request.City?.Trim();
                user.Country = request.Country?.Trim();
                user.ProvinceId = request.ProvinceId;

                var updateResult = await _userManager.UpdateAsync(user);
                if (!updateResult.Succeeded)
                {
                    result.Messages.AddRange(updateResult.Errors.Select(error => error.Description));
                    return result;
                }

                result.Success = true;
                result.UserId = user.Id;
                result.Email = user.Email ?? string.Empty;
                result.FirstName = user.FirstName;
                result.Messages.Add("Profile updated successfully.");
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Profile update failed for the authenticated user");
                result.Messages.Add("An unexpected error occurred while updating your profile.");
                return result;
            }
        }

        #region Login

       
        /// Authenticates a user with email and password
        /// Calls the API endpoint to set the authentication cookie
        /// NOTE: Auth state notification is handled by the caller (Login.razor.cs)
       
        /// <param name="request">Login request containing credentials</param>
        /// <returns>Authentication result with success status and user information</returns>
        public async Task<AuthResult> LoginAsync(LoginRequest request)
        {
            var result = new AuthResult();

            try
            {
                _logger.LogInformation("Login attempt for email: {Email}", request?.Email);

                if (request == null)
                {
                    result.Success = false;
                    result.Messages.Add("Login request cannot be null");
                    return result;
                }

                // ✅ IMPORTANT: Await each operation fully before starting the next one
                var user = await _userManager.FindByEmailAsync(request.Email);
                if (user == null)
                {
                    result.Success = false;
                    result.Messages.Add("Invalid email or password");
                    _logger.LogWarning("Login failed: User not found for email: {Email}", request.Email);
                    return result;
                }

                if (!user.IsActive)
                {
                    result.Success = false;
                    result.Messages.Add("Account is inactive. Please contact administrator.");
                    _logger.LogWarning("Login failed: Inactive account for email: {Email}", request.Email);
                    return result;
                }

                // ✅ Await before next operation
                var isLockedOut = await _userManager.IsLockedOutAsync(user);
                if (isLockedOut)
                {
                    result.Success = false;
                    result.Messages.Add("Account is locked due to multiple failed login attempts. Please try again later.");
                    _logger.LogWarning("Login failed: Account locked for email: {Email}", request.Email);
                    return result;
                }

                // ✅ Await before next operation
                var passwordValid = await _userManager.CheckPasswordAsync(user, request.Password);
                if (!passwordValid)
                {
                    // ✅ Await this operation
                    await _userManager.AccessFailedAsync(user);
                    result.Success = false;
                    result.Messages.Add("Invalid email or password");
                    _logger.LogWarning("Login failed: Invalid password for email: {Email}", request.Email);
                    return result;
                }

                // ✅ Await before next operation
                await _userManager.ResetAccessFailedCountAsync(user);

                if (user.BranchId == null)
                {
                    user.BranchId = 1;
                    _logger.LogInformation("Setting default BranchId for user: {Email}", request.Email);
                }

                user.LastLoginAt = DateTime.UtcNow;

                // ✅ Await this operation
                await _userManager.UpdateAsync(user);

                // ✅ Call the API endpoint to set the authentication cookie
                try
                {
                    _logger.LogInformation("Calling SignIn API endpoint for email: {Email}", request.Email);

                    var request_obj = _httpContextAccessor.HttpContext?.Request;
                    var baseUrl = $"{request_obj?.Scheme}://{request_obj?.Host}";
                    var apiUrl = $"{baseUrl}/api/auth/signin";

                    _logger.LogInformation("API URL: {ApiUrl}", apiUrl);

                    var response = await _httpClient.PostAsJsonAsync(apiUrl, request);

                    _logger.LogInformation("API Response Status: {StatusCode}", response.StatusCode);

                    if (!response.IsSuccessStatusCode)
                    {
                        result.Success = false;
                        var errorContent = await response.Content.ReadAsStringAsync();
                        result.Messages.Add($"Sign in failed: {response.StatusCode}");
                        _logger.LogError("SignIn API error: Status={StatusCode}, Content={Content}", response.StatusCode, errorContent);
                        return result;
                    }

                    var jsonContent = await response.Content.ReadAsStringAsync();
                    _logger.LogInformation("✓ SignIn API succeeded - Authentication cookie set");

                    result.Success = true;
                    result.UserId = user.Id;
                    result.Email = user.Email ?? string.Empty;
                    result.FirstName = user.FirstName ?? string.Empty;
                    result.Messages.Add("Login successful");

                    _logger.LogInformation("✓✓✓ Login and authentication successful for email: {Email}", request.Email);
                    return result;
                }
                catch (HttpRequestException ex)
                {
                    result.Success = false;
                    result.Messages.Add($"Connection error: {ex.Message}");
                    _logger.LogError(ex, "HttpRequestException during SignIn API call");
                    return result;
                }
                catch (Exception signInEx)
                {
                    result.Success = false;
                    result.Messages.Add($"Sign in error: {signInEx.Message}");
                    _logger.LogError(signInEx, "Exception during SignIn API call for email: {Email}", request.Email);
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Messages.Add($"Login error: {ex.Message}");
                _logger.LogError(ex, "Exception during login for email: {Email}", request?.Email);
                return result;
            }
        }

        #endregion

        #region Logout

       
        /// Logs out the current user
       
        /// <param name="user">The user principal to log out</param>
        public async Task LogoutAsync(ClaimsPrincipal user)
        {
            try
            {
                _logger.LogInformation("Logout requested");
                await _signInManager.SignOutAsync();
                _logger.LogInformation("User logged out successfully");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during logout");
                throw new InvalidOperationException("Error during logout", ex);
            }
        }

        #endregion

        #region Authentication State

       
        /// Checks if the current user is authenticated
       
        /// <returns>True if user is authenticated, false otherwise</returns>
        public async Task<bool> IsUserAuthenticatedAsync()
        {
            try
            {
                var authState = await _authenticationStateProvider.GetAuthenticationStateAsync();
                var isAuthenticated = authState.User.Identity?.IsAuthenticated ?? false;
                _logger.LogDebug("IsUserAuthenticatedAsync: {IsAuthenticated}", isAuthenticated);
                return isAuthenticated;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking authentication state");
                throw new InvalidOperationException("Error checking authentication state", ex);
            }
        }

       
        /// Gets the current authenticated user
        /// NOTE: UserId from claims is string, pass directly to FindByIdAsync
       
        /// <param name="user">The user principal</param>
        /// <returns>ApplicationUser if found, null otherwise</returns>
        public async Task<ApplicationUser?> GetCurrentUserAsync(ClaimsPrincipal user)
        {
            try
            {
                if (user?.Identity?.IsAuthenticated != true)
                {
                    _logger.LogDebug("GetCurrentUserAsync: User is not authenticated");
                    return null;
                }

                var userIdString = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrEmpty(userIdString))
                {
                    _logger.LogDebug("GetCurrentUserAsync: No NameIdentifier claim found");
                    return null;
                }

                if (!long.TryParse(userIdString, out var userId) || userId <= 0)
                {
                    _logger.LogWarning(
                        "GetCurrentUserAsync: Invalid NameIdentifier claim {UserId}",
                        userIdString);
                    return null;
                }

                // Blazor circuit-scoped UserManager instances share one DbContext.
                // Use the per-call Dapper repository for render-time profile reads.
                var appUser = await _userRepository.GetUserByIdAsync(userId);

                if (appUser != null)
                {
                    _logger.LogDebug("GetCurrentUserAsync: Found user {Email} with UserId {UserId}", appUser.Email, userIdString);
                }
                else
                {
                    _logger.LogDebug("GetCurrentUserAsync: User not found with UserId {UserId}", userIdString);
                }

                return appUser;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting current user");
                throw new InvalidOperationException("Error getting current user", ex);
            }
        }

        #endregion

        #region Claims and Roles

       
        /// Gets a specific claim value for the current user
       
        /// <param name="claimType">The type of claim to retrieve</param>
        /// <returns>Claim value if found, empty string otherwise</returns>
        public async Task<string> GetUserClaimAsync(string claimType)
        {
            try
            {
                var authState = await _authenticationStateProvider.GetAuthenticationStateAsync();
                var claimValue = authState.User.FindFirst(claimType)?.Value ?? string.Empty;
                _logger.LogDebug("GetUserClaimAsync: Claim {ClaimType} = {ClaimValue}", claimType, claimValue);
                return claimValue;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting user claim: {ClaimType}", claimType);
                throw new InvalidOperationException($"Error getting user claim: {claimType}", ex);
            }
        }

       
        /// Checks if the user has a specific role
       
        /// <param name="user">The user principal</param>
        /// <param name="role">The role to check</param>
        /// <returns>True if user has the role, false otherwise</returns>
        public async Task<bool> HasRoleAsync(ClaimsPrincipal user, string role)
        {
            try
            {
                if (user?.Identity?.IsAuthenticated != true)
                {
                    _logger.LogDebug("HasRoleAsync: User is not authenticated");
                    return false;
                }

                if (string.IsNullOrEmpty(role))
                {
                    _logger.LogDebug("HasRoleAsync: Role is null or empty");
                    return false;
                }

                var appUser = await GetCurrentUserAsync(user);
                if (appUser == null)
                {
                    _logger.LogDebug("HasRoleAsync: User not found in database");
                    return false;
                }

                var hasRole = await _userManager.IsInRoleAsync(appUser, role);
                _logger.LogDebug("HasRoleAsync: User {Email} has role {Role}: {HasRole}", appUser.Email, role, hasRole);
                return hasRole;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking user role: {Role}", role);
                throw new InvalidOperationException($"Error checking user role: {role}", ex);
            }
        }

        #endregion

        #region User Management

       
        /// Gets a user by email address
       
        /// <param name="email">The email address</param>
        /// <returns>ApplicationUser if found, null otherwise</returns>
        public async Task<ApplicationUser?> GetUserByEmailAsync(string email)
        {
            try
            {
                if (string.IsNullOrEmpty(email))
                {
                    _logger.LogDebug("GetUserByEmailAsync: Email is null or empty");
                    return null;
                }

                var user = await _userRepository.GetUserByEmailAsync(email);
                _logger.LogDebug("GetUserByEmailAsync: Found user for email {Email} with UserId {UserId}", email, user?.Id);
                return user;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting user by email: {Email}", email);
                throw new InvalidOperationException($"Error getting user by email: {email}", ex);
            }
        }



        #region User Management - NEW DAPPER METHODS

       
        /// Gets a user by email using Dapper (avoids DbContext concurrency)
        /// ✅ USE THIS METHOD INSTEAD OF GetUserByEmailAsync when you have DbContext conflicts
       
        public async Task<ApplicationUser?> GetUserByEmailDapperAsync(string email)
        {
            try
            {
                if (string.IsNullOrEmpty(email))
                {
                    _logger.LogDebug("GetUserByEmailDapperAsync: Email is null or empty");
                    return null;
                }

                _logger.LogInformation("GetUserByEmailDapperAsync: Looking up user by email (Dapper): {Email}", email);

                // ✅ Use Dapper repository instead of UserManager
                var user = await _userRepository.GetUserByEmailAsync(email);

                if (user != null)
                {
                    _logger.LogInformation("GetUserByEmailDapperAsync: Found user {Email} with UserId {UserId}", email, user.Id);
                }
                else
                {
                    _logger.LogWarning("GetUserByEmailDapperAsync: User not found for email: {Email}", email);
                }

                return user;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "GetUserByEmailDapperAsync: Error getting user by email: {Email}", email);
                throw new InvalidOperationException("Unable to retrieve the user by email.", ex);
            }
        }

       
        /// Gets a user by ID using Dapper (avoids DbContext concurrency)
        /// ✅ USE THIS METHOD INSTEAD OF GetUserByIdAsync when you have DbContext conflicts
       
        public async Task<ApplicationUser?> GetUserByIdDapperAsync(long userId)
        {
            try
            {
                if (userId <= 0)
                {
                    _logger.LogDebug("GetUserByIdDapperAsync: UserId is invalid: {UserId}", userId);
                    return null;
                }

                _logger.LogInformation("GetUserByIdDapperAsync: Looking up user by ID (Dapper): {UserId}", userId);

                // ✅ Use Dapper repository instead of UserManager
                var user = await _userRepository.GetUserByIdAsync(userId);

                if (user != null)
                {
                    _logger.LogInformation("GetUserByIdDapperAsync: Found user {Email} with UserId {UserId}", user.Email, userId);
                }
                else
                {
                    _logger.LogWarning("GetUserByIdDapperAsync: User not found for ID: {UserId}", userId);
                }

                return user;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "GetUserByIdDapperAsync: Error getting user by ID: {UserId}", userId);
                throw new InvalidOperationException($"Unable to retrieve the user with ID {userId}.", ex);
            }
        }

        #endregion
    


       
        /// Gets a user by user ID
        /// NOTE: userId is long, but FindByIdAsync expects string, so we convert it
       
        /// <param name="userId">The user ID (long)</param>
        /// <returns>ApplicationUser if found, null otherwise</returns>
        public async Task<ApplicationUser?> GetUserByIdAsync(long userId)
        {
            try
            {
                if (userId <= 0)
                {
                    _logger.LogDebug("GetUserByIdAsync: UserId is invalid: {UserId}", userId);
                    return null;
                }

                var user = await _userRepository.GetUserByIdAsync(userId);

                _logger.LogDebug("GetUserByIdAsync: Found user with ID {UserId}", userId);
                return user;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting user by ID: {UserId}", userId);
                throw new InvalidOperationException($"Error getting user by ID: {userId}", ex);
            }
        }

        #endregion
    }
}
