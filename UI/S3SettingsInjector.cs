namespace MusicBeePlugin.UI
{
  using System;
  using System.Drawing;
  using System.Linq;
  using System.Windows.Forms;
  using MusicBeePlugin.DiscordTools.Assets.Uploader;

  /// <summary>
  /// Adds S3 uploader controls to the existing DiscordBee settings form without editing the designer file.
  /// Call S3SettingsInjector.Attach(_settingsWindow, _settings) immediately after creating SettingsWindow.
  /// </summary>
  public static class S3SettingsInjector
  {
    private const string PanelName = "DiscordBeeS3SettingsPanel";

    public static void Attach(Form settingsWindow, Settings settings)
    {
      if (settingsWindow == null || settings == null)
      {
        return;
      }

      if (settingsWindow.Controls.Find(PanelName, true).Any())
      {
        return;
      }

      var container = FindLikelyContainer(settingsWindow) ?? settingsWindow;

      var group = new GroupBox
      {
        Name = PanelName,
        Text = "Album artwork uploader",
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Bottom,
        Padding = new Padding(8),
        Margin = new Padding(8),
      };

      var table = new TableLayoutPanel
      {
        ColumnCount = 2,
        AutoSize = true,
        Dock = DockStyle.Fill,
        Padding = new Padding(4),
      };
      table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
      table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
      group.Controls.Add(table);

      var backend = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 320 };
      backend.Items.Add(ArtworkUploaderFactory.BackendImgur);
      backend.Items.Add(ArtworkUploaderFactory.BackendS3);
      backend.SelectedItem = ArtworkUploaderFactory.NormalizeBackend(settings.ArtworkUploadBackend);
      backend.SelectedIndexChanged += (_, __) => settings.ArtworkUploadBackend = backend.SelectedItem?.ToString();
      AddRow(table, "Backend", backend);

      AddTextRow(table, "S3 endpoint", settings.S3Endpoint, v => settings.S3Endpoint = v, "Example: https://s3.bhs.io.cloud.ovh.net/");
      AddTextRow(table, "S3 region", settings.S3Region, v => settings.S3Region = v, "Example: bhs");
      AddTextRow(table, "S3 bucket", settings.S3Bucket, v => settings.S3Bucket = v, "Example: my-cover-bucket");
      AddTextRow(table, "Access key", settings.S3AccessKeyId, v => settings.S3AccessKeyId = v, string.Empty);
      AddTextRow(table, "Secret key", settings.S3SecretAccessKey, v => settings.S3SecretAccessKey = v, string.Empty, true);
      AddTextRow(table, "Key prefix", settings.S3KeyPrefix, v => settings.S3KeyPrefix = v, "Example: discordbee/covers");
      AddTextRow(table, "Public base URL", settings.S3PublicBaseUrl, v => settings.S3PublicBaseUrl = v, "Example: https://s3.bhs.io.cloud.ovh.net/my-cover-bucket");

      var forcePathStyle = new CheckBox { Checked = settings.S3ForcePathStyle, AutoSize = true, Text = "Use path-style S3 URLs/API calls" };
      forcePathStyle.CheckedChanged += (_, __) => settings.S3ForcePathStyle = forcePathStyle.Checked;
      AddRow(table, "Path-style", forcePathStyle);

      var publicReadAcl = new CheckBox { Checked = settings.S3UsePublicReadAcl, AutoSize = true, Text = "Set public-read ACL on uploaded objects" };
      publicReadAcl.CheckedChanged += (_, __) => settings.S3UsePublicReadAcl = publicReadAcl.Checked;
      AddRow(table, "ACL", publicReadAcl);

      var hint = new Label
      {
        AutoSize = true,
        MaximumSize = new Size(560, 0),
        Text = "For Discord to show covers, Public base URL must be reachable without authentication. " +
                 "For OVH, endpoint usually looks like https://s3.bhs.io.cloud.ovh.net/ and region is bhs. " +
                 "Uploads still require the configured access key and secret key; public-read only affects reads of uploaded cover objects."
      };
      AddRow(table, "Note", hint);

      container.Controls.Add(group);
      group.BringToFront();
    }

    private static Control FindLikelyContainer(Form form)
    {
      // Prefer an existing scrollable/panel-like content container if one exists.
      return form.Controls.Cast<Control>()
          .FirstOrDefault(c => c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel || c is TabControl);
    }

    private static void AddTextRow(TableLayoutPanel table, string label, string value, Action<string> setter, string helpText, bool password = false)
    {
      var textBox = new TextBox
      {
        Width = 360,
        Text = value ?? string.Empty,
        UseSystemPasswordChar = password,
      };

      textBox.TextChanged += (_, __) => setter(textBox.Text);
      AddRow(table, label, textBox);

      if (!string.IsNullOrWhiteSpace(helpText))
      {
        var help = new Label
        {
          AutoSize = true,
          MaximumSize = new Size(560, 0),
          Text = helpText,
          ForeColor = SystemColors.GrayText,
          Margin = new Padding(3, 0, 3, 6),
        };
        AddRow(table, string.Empty, help);
      }
    }

    private static void AddRow(TableLayoutPanel table, string labelText, Control control)
    {
      var row = table.RowCount++;
      table.RowStyles.Add(new RowStyle(SizeType.AutoSize));

      var label = new Label
      {
        AutoSize = true,
        Text = labelText,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(3, 6, 3, 3),
      };

      control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
      control.Margin = new Padding(3, 3, 3, 3);

      table.Controls.Add(label, 0, row);
      table.Controls.Add(control, 1, row);
    }
  }
}
