using DevExpress.XtraEditors;
using TaskFlow.Application.DTOs.Auth;
using TaskFlow.Application.Interfaces.Services;
using TaskFlow.Application.Services;
using TaskFlow.Desktop.Ui;
using TaskFlow.Infrastructure.DependencyInjection;

namespace TaskFlow.Desktop.Forms;

/// <summary>
/// Kayıt ekranı. Parola kuralları AuthenticationService sabitlerinden gösterilir; asıl doğrulama serviste yapılır.
/// Başarılı kayıtta <see cref="RegisteredEmail"/> doldurulur ve <see cref="DialogResult.OK"/> ile kapanır.
/// </summary>
public sealed class RegisterForm : BusyFormBase
{
    private const string RegisterButtonText = "&Kayıt Ol";

    private readonly ScopedOperationRunner _operations;
    private readonly TableLayoutPanel _content;
    private readonly TextEdit _displayName;
    private readonly TextEdit _email;
    private readonly TextEdit _password;
    private readonly TextEdit _passwordConfirm;
    private readonly CheckEdit _showPasswords;
    private readonly LabelControl _lengthHint;
    private readonly LabelControl _matchHint;
    private readonly LabelControl _message;
    private readonly SimpleButton _registerButton;
    private readonly SimpleButton _backLink;

    public RegisterForm(ScopedOperationRunner operations)
    {
        _operations = operations ?? throw new ArgumentNullException(nameof(operations));

        SuspendLayout();
        UiFactory.ConfigureDialog(this, "TaskFlow — Kayıt Ol");
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;

        _content = UiFactory.CreateContentTable();
        _content.SuspendLayout();

        _displayName = UiFactory.CreateTextEdit("Ad soyad", "Adınız ve soyadınız");
        _email = UiFactory.CreateTextEdit("E-posta", "ornek@alanadi.com");
        _password = UiFactory.CreateTextEdit("Parola", isPassword: true);
        _passwordConfirm = UiFactory.CreateTextEdit("Parola tekrar", isPassword: true);
        _showPasswords = UiFactory.CreateCheck("Parolaları &göster");
        _lengthHint = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Muted, new Padding(0, 4, 0, 0));
        _matchHint = UiFactory.CreateText(string.Empty, UiPalette.Small, UiPalette.Muted, new Padding(0, 4, 0, 0));
        _message = UiFactory.CreateMessageLabel();
        _registerButton = UiFactory.CreatePrimaryButton(RegisterButtonText);
        _backLink = UiFactory.CreateLinkButton("Girişe &dön");
        _backLink.Anchor = AnchorStyles.None;
        _backLink.Margin = new Padding(0, 14, 0, 0);
        _backLink.DialogResult = DialogResult.Cancel;

        UiFactory.AddRow(_content, UiFactory.CreateTitle("Hesap oluştur"));
        UiFactory.AddRow(_content, UiFactory.CreateSubtitle("TaskFlow'u kullanmaya başlamak için bilgilerinizi girin."));
        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("&Ad soyad"));
        UiFactory.AddRow(_content, _displayName);
        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("&E-posta"));
        UiFactory.AddRow(_content, _email);
        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("&Parola"));
        UiFactory.AddRow(_content, _password);
        UiFactory.AddRow(_content, _lengthHint);
        UiFactory.AddRow(_content, UiFactory.CreateFieldLabel("Parola &tekrar"));
        UiFactory.AddRow(_content, _passwordConfirm);
        UiFactory.AddRow(_content, _matchHint);
        UiFactory.AddRow(_content, _showPasswords);
        UiFactory.AddRow(_content, CreateRulesLabel());
        UiFactory.AddRow(_content, _message);
        UiFactory.AddRow(_content, _registerButton);
        UiFactory.AddRow(_content, _backLink);

        Controls.Add(_content);
        Controls.Add(UiFactory.CreateAccentBar());

        for (var i = 0; i < _content.Controls.Count; i++)
        {
            _content.Controls[i].TabIndex = i;
        }

        _password.EditValueChanged += (_, _) => UpdatePasswordHints();
        _passwordConfirm.EditValueChanged += (_, _) => UpdatePasswordHints();
        _showPasswords.CheckedChanged += (_, _) =>
        {
            _password.Properties.UseSystemPasswordChar = !_showPasswords.Checked;
            _passwordConfirm.Properties.UseSystemPasswordChar = !_showPasswords.Checked;
        };
        _registerButton.Click += async (_, _) => await RegisterAsync();
        AcceptButton = _registerButton;
        CancelButton = _backLink;
        ActiveControl = _displayName;
        UpdatePasswordHints();

        _content.ResumeLayout(false);
        _content.PerformLayout();
        ResumeLayout(false);
        PerformLayout();
    }

    /// <summary>Başarılı kayıttan sonra servisin döndürdüğü (normalize edilmiş) e-posta adresi.</summary>
    public string? RegisteredEmail { get; private set; }

    protected override Control BusyContainer => _content;

    protected override void ShowError(string message) => UiFactory.ShowMessage(_message, message);

    protected override void OnBusyChanged(bool isBusy) =>
        _registerButton.Text = isBusy ? "Hesap oluşturuluyor…" : RegisterButtonText;

    private static LabelControl CreateRulesLabel()
    {
        var rules =
            "Parola kuralları" + Environment.NewLine +
            $"•  {AuthenticationService.MinimumPasswordLength}–{AuthenticationService.MaximumPasswordLength} karakter uzunluğunda olmalıdır." + Environment.NewLine +
            "•  Harf, rakam veya sembol zorunluluğu yoktur; kolay hatırlanan uzun bir cümle kullanabilirsiniz." + Environment.NewLine +
            "•  Boşluklar dahil her karakter sayılır; parola yalnızca boşluktan oluşamaz.";
        return UiFactory.CreateText(rules, UiPalette.Small, UiPalette.Muted, new Padding(0, 14, 0, 0));
    }

    /// <summary>
    /// Yalnızca bilgilendirme amaçlı anlık ipuçları; uzunluk servisle aynı biçimde (Unicode karakter) sayılır.
    /// Kayıt düğmesi engellenmez, son karar AuthenticationService'indir.
    /// </summary>
    private void UpdatePasswordHints()
    {
        var password = _password.Text;
        var length = password.EnumerateRunes().Count();
        var (lengthText, lengthColor) = length switch
        {
            0 => ($"En az {AuthenticationService.MinimumPasswordLength} karakter girin.", UiPalette.Muted),
            _ when string.IsNullOrWhiteSpace(password) => ("Parola yalnızca boşluktan oluşamaz.", UiPalette.Error),
            < AuthenticationService.MinimumPasswordLength =>
                ($"{length} karakter — {AuthenticationService.MinimumPasswordLength - length} karakter daha gerekli.", UiPalette.Error),
            > AuthenticationService.MaximumPasswordLength =>
                ($"{length} karakter — en fazla {AuthenticationService.MaximumPasswordLength} karakter olabilir.", UiPalette.Error),
            _ => ($"{length} karakter — uzunluk uygun.", UiPalette.Success)
        };
        SetHint(_lengthHint, lengthText, lengthColor);

        var confirm = _passwordConfirm.Text;
        if (confirm.Length == 0)
        {
            SetHint(_matchHint, string.Empty, UiPalette.Muted);
        }
        else if (PasswordsMatch())
        {
            SetHint(_matchHint, "Parolalar eşleşiyor.", UiPalette.Success);
        }
        else
        {
            SetHint(_matchHint, "Parolalar eşleşmiyor.", UiPalette.Error);
        }
    }

    private static void SetHint(LabelControl label, string text, Color color)
    {
        label.Text = text;
        label.Appearance.ForeColor = color;
        label.Visible = text.Length > 0;
    }

    private bool PasswordsMatch() => string.Equals(_password.Text, _passwordConfirm.Text, StringComparison.Ordinal);

    private Task RegisterAsync() => RunExclusiveAsync(async cancellationToken =>
    {
        UiFactory.ShowMessage(_message, null);

        if (!PasswordsMatch())
        {
            UiFactory.ShowMessage(_message, "Parolalar eşleşmiyor. Lütfen parolayı tekrar girin.");
            return _passwordConfirm;
        }

        // Ad, e-posta ve parola kuralları AuthenticationService'te doğrulanır; burada tekrarlanmaz.
        var request = new RegisterRequest
        {
            DisplayName = _displayName.Text,
            Email = _email.Text,
            Password = _password.Text
        };
        var result = await _operations.RunInBackgroundAsync<IAuthenticationService, AuthenticationResult>(
            (authentication, token) => authentication.RegisterAsync(request, token),
            cancellationToken);

        if (!IsAlive)
        {
            return null;
        }

        if (result.IsSuccess && result.User is not null)
        {
            RegisteredEmail = result.User.Email;
            DialogResult = DialogResult.OK;
            return null;
        }

        UiFactory.ShowMessage(_message, result.ErrorMessage ?? "Hesap oluşturulamadı. Lütfen tekrar deneyin.");
        return result.Status == AuthenticationStatus.EmailAlreadyExists ? _email : FirstEmptyFieldOrPassword();
    });

    private Control FirstEmptyFieldOrPassword()
    {
        if (string.IsNullOrWhiteSpace(_displayName.Text))
        {
            return _displayName;
        }

        return string.IsNullOrWhiteSpace(_email.Text) ? _email : _password;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _password.Text = string.Empty;
        _passwordConfirm.Text = string.Empty;
        base.OnFormClosed(e);
    }
}
