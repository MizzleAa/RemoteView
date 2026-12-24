using RemoteView.App.Resources;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>CM-07 profile editor (S): name rules, the password protected on save and never decrypted, removal, dirty state.</summary>
public sealed class CredentialProfileEditorViewModelTests
{
    private static CredentialProfileEditorViewModel New(TestApp app)
    {
        var editor = app.CreateProfileEditor();
        editor.InitializeNew();
        return editor;
    }

    private static CredentialProfileEditorViewModel Edit(TestApp app, Guid id)
    {
        var editor = app.CreateProfileEditor();
        editor.InitializeEdit(id);
        return editor;
    }

    [Fact]
    public async Task Save_New_AddsTheProfileWithAProtectedPassword()
    {
        var app = TestApp.WithSample();
        var editor = New(app);
        Assert.Equal(Strings.ProfileEditor_NewTitle, editor.Title);
        Assert.Equal("Modal.ProfileEditor", editor.AutomationId);

        editor.Name = "  운영 관리자 ";
        editor.UserName = "admin";
        editor.Domain = " CONTOSO ";
        editor.Password = DummySecrets.Password;
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.True(editor.Result);
        var profile = Assert.Single(app.Store.Saved.CredentialProfiles);
        Assert.Equal(editor.SavedProfileId, profile.Id);
        Assert.Equal("운영 관리자", profile.Name);
        Assert.Equal("admin", profile.UserName);
        Assert.Equal("CONTOSO", profile.Domain);
        Assert.Equal(FakeCredentialProtector.Scheme, profile.Password!.Scheme);
        Assert.DoesNotContain(DummySecrets.Password, profile.Password.Data, StringComparison.Ordinal);
        Assert.Equal(DummySecrets.Password, app.Protector.Unprotect(profile.Password));
        Assert.Equal(string.Empty, editor.Password);
    }

    [Fact]
    public async Task Save_NoPassword_StoresNone()
    {
        var app = TestApp.WithSample();
        var editor = New(app);

        editor.Name = "dev";
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.Null(Assert.Single(app.Store.Saved.CredentialProfiles).Password);
        Assert.Equal(0, app.Protector.ProtectCalls);
    }

    [Theory]
    [InlineData("운영 관리자")]
    [InlineData(" 운영 관리자 ")]
    [InlineData("OPS")]
    public async Task Save_NameUsedByAnotherProfile_ShowsTheErrorIgnoringCaseAndSpaces(string name)
    {
        var app = ProfileSample.Create();
        app.Catalog.AddProfile(new CredentialProfile { Id = Guid.NewGuid(), Name = "ops" });
        var editor = New(app);

        editor.Name = name;
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.False(editor.Result);
        Assert.Equal(Strings.Validation_ProfileNameDuplicate, editor.GetFirstError(nameof(editor.Name)));
        Assert.Equal(0, app.Store.SaveCount);
    }

    [Fact]
    public async Task Save_NameEmpty_ShowsTheRequiredError()
    {
        var app = TestApp.WithSample();
        var editor = New(app);
        Assert.Null(editor.GetFirstError(nameof(editor.Name))); // Not before the user tried.

        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.False(editor.Result);
        Assert.Equal(Strings.Validation_NameRequired, editor.GetFirstError(nameof(editor.Name)));
        Assert.Empty(app.Catalog.CredentialProfiles);
    }

    [Fact]
    public async Task Edit_StoredPasswordUntouched_KeepsTheSecretWithoutDecrypting()
    {
        var app = ProfileSample.Create();
        var stored = app.Catalog.FindProfile(ProfileSample.Ops)!.Password;
        var editor = Edit(app, ProfileSample.Ops);
        Assert.Equal(Strings.ProfileEditor_EditTitle, editor.Title);
        Assert.True(editor.HasStoredPassword);
        Assert.Equal(Strings.Editor_PasswordStored, editor.PasswordPlaceholder);
        Assert.Equal(string.Empty, editor.Password);

        editor.Name = "운영 관리자 (본사)";
        await editor.PrimaryCommand.ExecuteAsync(null);

        var profile = app.Catalog.FindProfile(ProfileSample.Ops)!;
        Assert.Equal("운영 관리자 (본사)", profile.Name);
        Assert.Equal(stored, profile.Password);
        Assert.Equal(0, app.Protector.UnprotectCalls);
        Assert.Equal(0, app.Protector.ProtectCalls);
    }

    [Fact]
    public async Task Edit_SameNameAsItself_IsAllowed()
    {
        var app = ProfileSample.Create();
        var editor = Edit(app, ProfileSample.Ops);

        editor.UserName = "administrator";
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.True(editor.Result);
        Assert.Equal("administrator", app.Catalog.FindProfile(ProfileSample.Ops)!.UserName);
    }

    [Fact]
    public async Task Edit_RemoveStoredPassword_ClearsIt()
    {
        var app = ProfileSample.Create();
        var editor = Edit(app, ProfileSample.Ops);

        editor.RemoveStoredPasswordCommand.Execute(null);
        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.Null(app.Catalog.FindProfile(ProfileSample.Ops)!.Password);
    }

    [Fact]
    public async Task Edit_NewValues_ReachEveryConnectionUsingTheProfile()
    {
        var app = ProfileSample.Create();
        var editor = Edit(app, ProfileSample.Ops);

        editor.UserName = "ops-admin";
        await editor.PrimaryCommand.ExecuteAsync(null);

        // db-01 gets the profile through its folder.
        var db = app.Catalog.Resolve(TestApp.Db01);
        Assert.Equal("ops-admin", db.Credentials.UserName);
        Assert.Equal(ProfileSample.Ops, db.CredentialProfileId);
    }

    [Fact]
    public void IsDirty_SetByEdits_NotByLoading()
    {
        var editor = Edit(ProfileSample.Create(), ProfileSample.Ops);
        Assert.False(editor.IsDirty);

        editor.Domain = "FABRIKAM";

        Assert.True(editor.IsDirty);
    }

    [Fact]
    public void OnClosed_DropsTheTypedPassword()
    {
        var editor = New(TestApp.WithSample());
        editor.Password = DummySecrets.Password;

        editor.OnClosed();

        Assert.Equal(string.Empty, editor.Password);
    }

    [Fact]
    public void Save_ReadOnlyCatalog_IsDisabled()
    {
        var editor = New(new TestApp(loadFailure: new Core.Abstractions.DataStoreException("broken")));

        Assert.False(editor.PrimaryCommand.CanExecute(null));
    }

    [Fact]
    public void InitializeEdit_UnknownProfile_Throws() =>
        Assert.Throws<ArgumentException>(() => TestApp.WithSample().CreateProfileEditor().InitializeEdit(Guid.NewGuid()));
}

/// <summary>
/// CM-07 "프로필을 바꾸면 그 프로필을 쓰는 모든 연결에 반영" with sessions open (M4 R12): the sessions that use the profile —
/// directly or through their folder — are marked to reconnect with the new values; the others are not.
/// </summary>
public sealed class ProfileSessionTests
{
    [Fact]
    public void ProfileUpdate_MarksOpenSessionsWithNewSettings()
    {
        var app = ProfileSample.Create();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));    // Through the 운영 folder.
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Files01)); // "개발 계정" directly.
        app.Sessions.Open(app.Catalog.Resolve(TestApp.JumpHost)); // No profile.
        var profile = app.Catalog.FindProfile(ProfileSample.Ops)!;

        app.Catalog.UpdateProfile(profile with { UserName = "ops-admin" });

        Assert.True(Session(app, TestApp.Db01).HasNewSettings);
        Assert.False(Session(app, TestApp.Files01).HasNewSettings);
        Assert.False(Session(app, TestApp.JumpHost).HasNewSettings);
    }

    [Fact]
    public void ProfileDelete_MarksItsSessions_AndTheyReconnectAskingForCredentials()
    {
        var app = ProfileSample.Create();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Files01));

        app.Catalog.DeleteProfile(ProfileSample.Dev);

        var session = Session(app, TestApp.Files01);
        Assert.True(session.HasNewSettings);
        Assert.Equal(CredentialMode.Prompt, app.Catalog.Resolve(TestApp.Files01).Credentials.Mode);
        Assert.Equal("dev", app.Catalog.Resolve(TestApp.Files01).Credentials.UserName);
    }

    private static Sessions.SessionViewModel Session(TestApp app, Guid connectionId) =>
        app.Sessions.Sessions.Single(session => session.ConnectionId == connectionId);
}
