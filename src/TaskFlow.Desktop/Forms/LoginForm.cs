using DevExpress.XtraEditors;
using TaskFlow.Application.DTOs.Auth;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Desktop.Session;
using TaskFlow.Desktop.Ui;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Forms;

/// <summary>
/// Giriş ekranı. Başarılı girişte oturumu açar ve <see cref="DialogResult.OK"/> ile kapanır; kullanıcı formu
/// kapatırsa uygulama sonlanır. Giriş isteği her seferinde yeni bir DI scope'unda çalışır.
/// </summary>
public sealed class LoginForm : BusyFormBase
{
    private const string LoginButtonText = "&Giriş Yap";

    private readonly ScopedOperationRunner _operations;
    private readonly CurrentUserSession _session;
    private readonly TableLayoutPanel _content;
    private readonly TextEdit _email;
    private readonly TextEdit _password;
    private readonly CheckEdit _showPassword;
    private readonly LabelControl _message;
    private readonly SimpleButton _loginButton;
    private readonly SimpleButton _registerLink;

    public LoginForm(ScopedOperationRunner operations, CurrentUserSession session)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));
        _session = session ?? throw new ArgumentNullException(nameof(session));

        SuspendLayout();
        UiFactory.ConfigureDialog(this, "TaskFlow — Giriş");

        _content = UiFactory.CreateContentTable();
        _content.SuspendLayout();

        _email = UiFactory.CreateTextEdit("E-posta", "ornek@alanadi.com");
        _password = UiFactory.CreateTextEdit("Parola", isPassword: true);
        _showPassword = UiFactory.CreateCheck("Parolayı &göster");
        _message = UiFactory.CreateMessageLabel();
        _loginButton = UiFactory.CreatePrimaryButton(LoginButtonText);
        _registerLink = UiFactory.CreateLinkButton("&Kayıt Ol");

        UiFactory.AddRow(_content, UiFactory.CreateTitle("TaskFlow"));
        UiFactory.AddRow(_content, UiFactory.CreateSubtitle("Projelerinizi ve görevlerinizi tek yerden yönetin."));
        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("&E-posta"));
        UiFactory.AddRow(_content, _email);
        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("&Parola"));
        UiFactory.AddRow(_content, _password);
        UiFactory.AddRow(_content, _showPassword);
        UiFactory.AddRow(_content, _message);
        UiFactory.AddRow(_content, _loginButton);
        UiFactory.AddRow(_content, CreateRegisterRow());

        Controls.Add(_content);
        Controls.Add(UiFactory.CreateAccentBar());

        // Etiket → alan sırası Alt kısayollarının ve Tab gezinmesinin doğru çalışmasını sağlar.
        for (var i = 0; i < _content.Controls.Count; i++)
        {
            _content.Controls[i].TabIndex = i;
        }

        _showPassword.CheckedChanged += (_, _) => _password.Properties.UseSystemPasswordChar = !_showPassword.Checked;
        _loginButton.Click += async (_, _) => await LoginAsync();
        _registerLink.Click += (_, _) => OpenRegistration();
        AcceptButton = _loginButton;
        ActiveControl = _email;

        _content.ResumeLayout(false);
        _content.PerformLayout();
        ResumeLayout(false);
        PerformLayout();
    }

    protected override Control BusyContainer => _content;

    protected override void ShowError(string message) => UiFactory.ShowMessage(_message, message);

    protected override void OnBusyChanged(bool isBusy) =>
        _loginButton.Text = isBusy ? "Giriş yapılıyor…" : LoginButtonText;

    private FlowLayoutPanel CreateRegisterRow()
    {
        var row = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.None,
            WrapContents = false,
            Margin = new Padding(0, 16, 0, 0),
            BackColor = Color.Transparent
        };
        var prompt = new LabelControl
        {
            Text = "Hesabın yok mu?",
            Margin = new Padding(0, 6, 4, 0),
            Appearance = { Font = UiPalette.Body, ForeColor = UiPalette.Muted, Options = { UseFont = true, UseForeColor = true } }
        };
        row.Controls.Add(prompt);
        row.Controls.Add(_registerLink);
        return row;
    }

    private Task LoginAsync() => RunExclusiveAsync(async cancellationToken =>
    {
        UiFactory.ShowMessage(_message, null);

        // Doğrulama kuralları AuthenticationService'tedir; burada tekrarlanmaz.
        var request = new LoginRequest { Email = _email.Text, Password = _password.Text };
        var result = await _operations.RunInBackgroundAsync<IAuthenticationService, AuthenticationResult>(
            (authentication, token) => authentication.LoginAsync(request, token),
            cancellationToken);

        if (!IsAlive)
        {
            return null;
        }

        if (result.IsSuccess && result.User is not null)
        {
            _session.SignIn(result.User);
            _password.Text = string.Empty;
            DialogResult = DialogResult.OK;
            return null;
        }

        UiFactory.ShowMessage(_message, result.ErrorMessage ?? "Giriş yapılamadı. Lütfen tekrar deneyin.");
        if (result.Status == AuthenticationStatus.InvalidCredentials)
        {
            _password.Text = string.Empty;
            return _password;
        }

        return string.IsNullOrWhiteSpace(_email.Text) ? _email : _password;
    });

    private void OpenRegistration()
    {
        if (IsBusy || !IsAlive)
        {
            return;
        }

        using var registerForm = new RegisterForm(_operations);
        if (registerForm.ShowDialog(this) != DialogResult.OK || !IsAlive || registerForm.RegisteredEmail is not { } email)
        {
            return;
        }

        _email.Text = email;
        _password.Text = string.Empty;
        UiFactory.ShowMessage(_message, "Hesabınız oluşturuldu. Parolanızı girerek giriş yapabilirsiniz.", isError: false);
        _password.Focus();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _password.Text = string.Empty;
        base.OnFormClosed(e);
    }
}
