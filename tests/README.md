# Raj Financial Test Suite

This directory contains the test projects for Raj Financial. The tests are organized into three categories following best practices for .NET applications.

## Test Projects

### 1. Unit (`tests/Api.Tests/`)

**Purpose**: Fast, isolated tests that verify individual components, services, and business logic.

**Framework**: xUnit with .NET 10

**Characteristics**:
- No external dependencies (databases, APIs, file system)
- Fast execution (milliseconds per test)
- High test coverage
- Run in CI pipeline before deployment

**Example Test**:
```csharp
[Fact]
public void Calculator_Add_ReturnsCorrectSum()
{
    // Arrange
    var calculator = new Calculator();
    
    // Act
    var result = calculator.Add(2, 3);
    
    // Assert
    Assert.Equal(5, result);
}
```

**When to Add Tests**:
- New business logic
- New utility methods
- Data transformations
- Validation logic
- Pure functions

**In-process BDD (narrow exception)**: `tests/Api.Tests/Features/` holds a few Reqnroll `.feature` files tagged `@inprocess`, for startup and configuration behavior that can't be safely observed over HTTP against the Functions host. They run in-process with the unit tests, with no host, network or real credentials. Anything observable over HTTP still belongs in IntegrationTests. The rules are in the [Api.Tests in-process exception](Api.Tests/AGENTS.md#in-process-bdd-exception).

### 2. IntegrationTests (`tests/IntegrationTests/`)

**Purpose**: Test interactions between components, including database access, API calls, and external services.

**Framework**: [Reqnroll](https://reqnroll.net/) BDD on top of the xUnit runner (.NET 10). Scenarios live in `*.feature` files; step definitions are C# under `StepDefinitions/`. The local suite connects to the HTTPS Functions host and loopback chat stub started by the [integration test launcher](IntegrationTests/README.md#running-locally).

**Characteristics**:
- Tests multiple components working together against a running Functions host
- Uses the SQL container brought up by `docker-compose.dev.yml`
- Slower than unit tests (seconds per scenario)
- Verifies HTTP routes, auth, role mapping, JIT provisioning, etc.

**Example Scenario** (`Features/Assets.feature`):
```gherkin
Scenario: Owner retrieves their own assets
  Given the Functions host is running
  And a UserProfile exists for an authenticated user
  When I send an authenticated GET request to "/api/assets"
  Then the HTTP response status should be 200
  And the response body should be a JSON array
```

**When to Add Tests**:
- Database operations
- API endpoint integration
- Authentication/authorization flows
- Third-party service integration
- Configuration validation

### 3. End-to-End Tests (`tests/e2e/`)

**Purpose**: End-to-end tests that verify user workflows from the browser perspective using Playwright.

**Framework**: Cucumber.js + Playwright (TypeScript / Node), driven from
`tests/e2e/`. The .feature files live under `tests/e2e/features` and step
definitions under `tests/e2e/step-definitions`.

**Characteristics**:
- Tests complete user scenarios
- Runs against deployed environments
- Uses real browsers (Chromium)
- Slowest tests (seconds to minutes)
- Runs after deployment in CI/CD

**Example Step Definition** (TypeScript):
```ts
When('the user logs in with valid credentials', async function () {
  await this.page.goto(`${process.env.BASE_URL}/login`);
  await this.page.fill('#email', 'user@example.com');
  await this.page.fill('#password', 'password123');
  await this.page.click("button[type='submit']");
  await this.page.waitForURL('**/dashboard');
});
```

**When to Add Tests**:
- Critical user workflows (login, checkout, etc.)
- Navigation flows
- Form submissions
- UI interactions
- Smoke tests for deployments

## Running Tests Locally

### Unit Tests
```powershell
# Run all unit tests
dotnet test tests/Api.Tests

# Run with verbose output
dotnet test tests/Api.Tests --verbosity detailed

# Run specific test
dotnet test tests/Api.Tests --filter "FullyQualifiedName~Calculator_Add"

# Run the in-process BDD scenarios only
dotnet test tests/Api.Tests --filter "Category=inprocess"
```

### Integration Tests
```powershell
# 1. Bring up the local stack (SQL + Azurite, applies migrations).
pwsh ./scripts/dev-up.ps1

# 2. Start the HTTPS Functions host and local Ask chat stub from the repo root.
#    Leave Ai__Safety__Multimodal__AllowAttachments unset.
node tests/IntegrationTests/Support/ask-chat-stub.cjs

# 3. In another shell, run the printed RAJFIN_ASK_STUB_PORT assignment, then:
dotnet test tests/IntegrationTests

# Filter by tag or scenario name:
dotnet test tests/IntegrationTests --filter "FullyQualifiedName~Assets"
```

### End-to-End Tests
```powershell
# Install Playwright browsers (first time only)
cd tests/e2e
npm ci
npm run playwright:install

# Run tests against local development server
$env:BASE_URL = "http://localhost:5173"
npm test

# Run tests against deployed environment
$env:BASE_URL = "https://your-app.azurestaticapps.net"
npm test
```

## CI/CD Integration

### GitHub Actions Workflow

The [Static Web Apps workflow](../.github/workflows/azure-static-web-apps-gray-cliff-072f3b510.yml) runs these jobs:

1. **Build client** and **Client unit tests**
   - Run in parallel, before any deployment
   - Client unit tests also runs the tests for the preview redirect URI planner (`.github/scripts/preview-redirect-uris.tests.cjs`)
   - Both must pass for deployment to proceed

2. **Static Web App**
   - Deploys the built client through the reusable [swa-workflows](https://github.com/jamesconsultingllc/swa-workflows) workflow
   - Deploys to production, the `develop` preview, or a branch or pull request preview

3. **E2E tests**
   - Not run by any workflow yet
   - Run them against a deployed environment by setting `BASE_URL` to its URL (see [End-to-End Tests](#end-to-end-tests))

[Client CI](../.github/workflows/client-ci.yml) also tests and builds Client and Shared changes on pull requests, independently of deployment.

### Environment Variables

Tests can access environment variables:

```csharp
var baseUrl = Environment.GetEnvironmentVariable("BASE_URL") ?? "http://localhost:5000";
```

## Test Organization Best Practices

### 1. Naming Conventions
```
MethodName_StateUnderTest_ExpectedBehavior

Examples:
- Calculator_Add_WithPositiveNumbers_ReturnsSum
- UserService_CreateUser_WithInvalidEmail_ThrowsException
- LoginPage_Submit_WithValidCredentials_RedirectsToDashboard
```

### 2. Arrange-Act-Assert Pattern
```csharp
[Fact]
public void TestMethod()
{
    // Arrange - Set up test data and dependencies
    var input = "test data";
    var expected = "expected result";
    
    // Act - Execute the code under test
    var actual = MethodUnderTest(input);
    
    // Assert - Verify the results
    Assert.Equal(expected, actual);
}
```

### 3. Test Independence
- Each test should be independent
- Tests should not rely on execution order
- Clean up resources in Dispose/DisposeAsync
- Use fresh instances or reset state between tests

### 4. Test Data
- Use meaningful test data
- Avoid magic numbers/strings
- Consider test data builders for complex objects
- Use constants for commonly used values

## Common Testing Patterns

### Async Testing
```csharp
[Fact]
public async Task AsyncMethod_ReturnsExpectedResult()
{
    // Arrange
    var service = new MyService();
    
    // Act
    var result = await service.GetDataAsync();
    
    // Assert
    Assert.NotNull(result);
}
```

### Exception Testing
```csharp
[Fact]
public void Method_WithInvalidInput_ThrowsException()
{
    // Arrange
    var service = new MyService();
    
    // Act & Assert
    Assert.Throws<ArgumentException>(() => service.Process(null));
}
```

### Theory Tests (Parameterized)
```csharp
[Theory]
[InlineData(2, 3, 5)]
[InlineData(0, 0, 0)]
[InlineData(-1, 1, 0)]
public void Add_WithVariousInputs_ReturnsCorrectSum(int a, int b, int expected)
{
    // Arrange
    var calculator = new Calculator();
    
    // Act
    var result = calculator.Add(a, b);
    
    // Assert
    Assert.Equal(expected, result);
}
```

### Playwright Page Object Pattern
```csharp
public class LoginPage
{
    private readonly IPage _page;
    
    public LoginPage(IPage page) => _page = page;
    
    public async Task NavigateAsync() => 
        await _page.GotoAsync("/login");
    
    public async Task LoginAsync(string email, string password)
    {
        await _page.FillAsync("#email", email);
        await _page.FillAsync("#password", password);
        await _page.ClickAsync("button[type='submit']");
    }
}

// Usage in test
[Fact]
public async Task UserCanLogin()
{
    var page = await _browser.NewPageAsync();
    var loginPage = new LoginPage(page);
    
    await loginPage.NavigateAsync();
    await loginPage.LoginAsync("user@test.com", "password");
    
    await page.WaitForURLAsync("**/dashboard");
}
```

## Useful xUnit Attributes

- `[Fact]` - Single test method
- `[Theory]` - Parameterized test
- `[InlineData]` - Provide test data inline
- `[MemberData]` - Provide test data from method/property
- `[ClassData]` - Provide test data from class
- `[Skip]` - Temporarily skip a test
- `[Trait]` - Categorize tests (e.g., `[Trait("Category", "Integration")]`)

## Test Coverage

To generate test coverage reports:

```powershell
# Install coverlet global tool (first time only)
dotnet tool install --global coverlet.console

# Run tests with coverage
dotnet test /p:CollectCoverage=true /p:CoverletOutputFormat=opencover

# Generate HTML report (requires ReportGenerator)
dotnet tool install --global dotnet-reportgenerator-globaltool
reportgenerator -reports:coverage.opencover.xml -targetdir:coverage-report
```

## Resources

- [xUnit Documentation](https://xunit.net/)
- [Playwright for .NET](https://playwright.dev/dotnet/)
- [.NET Testing Best Practices](https://docs.microsoft.com/en-us/dotnet/core/testing/unit-testing-best-practices)
- [Blazor Testing Documentation](https://learn.microsoft.com/en-us/aspnet/core/blazor/test)

## Contributing

When adding tests:
1. Follow the existing structure and naming conventions
2. Ensure tests are independent and repeatable
3. Add meaningful assertions
4. Document complex test scenarios
5. Run all tests before committing
6. Maintain or improve test coverage

## Current Status

⚠️ **Initial Setup**: The test projects are currently stubs with sample tests. Replace these with actual tests for your Blazor application once you have implemented features.

### Next Steps
1. Implement Blazor Client project
2. Add business logic to shared library
3. Write unit tests for business logic
4. Add integration tests for API endpoints
5. Create acceptance tests for user workflows

