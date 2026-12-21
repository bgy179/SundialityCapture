namespace SundialityCapture
{
    using System;
    using System.Drawing;
    using System.Security.Cryptography;
    using System.Text;
    using System.Windows.Forms;
    using Microsoft.Win32;

    internal sealed class DeepSeekSettingsStore
    {
        private const string ValueName = "DeepSeekApiKey";
        private readonly string registryPath;

        public DeepSeekSettingsStore() : this(@"Software\SundialityCapture")
        {
        }

        internal DeepSeekSettingsStore(string registryPath)
        {
            this.registryPath = registryPath;
        }

        public string Load()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(registryPath, false))
            {
                if (key == null)
                    return null;
                object value = key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (value == null)
                    return null;
                byte[] encrypted = value as byte[];
                if (encrypted == null)
                    throw new InvalidOperationException("The saved API key has an invalid format. Replace it in DeepSeek Settings.");
                byte[] plaintext = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                try
                {
                    string result = new UTF8Encoding(false, true).GetString(plaintext);
                    if (String.IsNullOrWhiteSpace(result))
                        throw new InvalidOperationException("The saved API key is empty. Replace it in DeepSeek Settings.");
                    return result;
                }
                finally
                {
                    Array.Clear(plaintext, 0, plaintext.Length);
                }
            }
        }

        public void Save(string value)
        {
            if (String.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Enter an API key to save.");
            byte[] plaintext = Encoding.UTF8.GetBytes(value.Trim());
            try
            {
                byte[] encrypted = ProtectedData.Protect(plaintext, null, DataProtectionScope.CurrentUser);
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(registryPath))
                {
                    if (key == null)
                        throw new InvalidOperationException("Could not open the application settings.");
                    key.SetValue(ValueName, encrypted, RegistryValueKind.Binary);
                }
            }
            finally
            {
                Array.Clear(plaintext, 0, plaintext.Length);
            }
        }

        public void Delete()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(registryPath, true))
            {
                if (key != null)
                    key.DeleteValue(ValueName, false);
            }
        }

        public string Resolve(string environmentKey)
        {
            string key = Load();
            if (key != null)
                return key;
            if (!String.IsNullOrWhiteSpace(environmentKey))
                return environmentKey.Trim();
            throw new InvalidOperationException("Set your API key in DeepSeek Settings.");
        }
    }

    internal sealed class DeepSeekSettingsForm : Form
    {
        private readonly DeepSeekSettingsStore store = new DeepSeekSettingsStore();
        private readonly TextBox apiKey;
        private readonly Label state;

        public DeepSeekSettingsForm()
        {
            Text = "DeepSeek Settings";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(480, 190);

            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.Padding = new Padding(12);
            layout.ColumnCount = 1;
            layout.RowCount = 5;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label explanation = new Label();
            explanation.Text = "DeepSeek API Key (stored securely for this Windows user):";
            explanation.AutoSize = true;
            layout.Controls.Add(explanation, 0, 0);

            apiKey = new TextBox();
            apiKey.Dock = DockStyle.Fill;
            apiKey.UseSystemPasswordChar = true;
            layout.Controls.Add(apiKey, 0, 1);

            state = new Label();
            state.AutoSize = true;
            state.Text = "Checking settings...";
            layout.Controls.Add(state, 0, 2);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.AutoSize = true;
            Button save = new Button();
            save.Text = "Save";
            save.AutoSize = true;
            save.Click += SaveKey;
            buttons.Controls.Add(save);
            Button delete = new Button();
            delete.Text = "Delete saved key";
            delete.AutoSize = true;
            delete.Click += DeleteKey;
            buttons.Controls.Add(delete);
            Button close = new Button();
            close.Text = "Close";
            close.AutoSize = true;
            close.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(close);
            CancelButton = close;
            layout.Controls.Add(buttons, 0, 4);
            Controls.Add(layout);

            try
            {
                state.Text = store.Load() == null ? "No key saved." : "A key is saved. Enter a new key to replace it.";
            }
            catch (Exception ex)
            {
                state.Text = "Could not read the saved key.";
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SaveKey(object sender, EventArgs e)
        {
            try
            {
                store.Save(apiKey.Text);
                apiKey.Clear();
                state.Text = "Key saved.";
            }
            catch (Exception ex)
            {
                state.Text = "Could not save the key.";
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DeleteKey(object sender, EventArgs e)
        {
            if (MessageBox.Show(this, "Delete the saved API key? An environment variable, if set, can still be used.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            try
            {
                store.Delete();
                apiKey.Clear();
                state.Text = "Saved key deleted.";
            }
            catch (Exception ex)
            {
                state.Text = "Could not delete the saved key.";
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
