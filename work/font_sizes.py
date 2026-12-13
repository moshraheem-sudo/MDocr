from pathlib import Path
import re
root = Path(__file__).resolve().parents[1] / 'native-wpf' / 'Moss.Native'
path = root / 'MainWindow.xaml'
text = path.read_text(encoding='utf-8')
text = text.replace('<StatusBar DockPanel.Dock="Bottom" Height="30"', '<StatusBar DockPanel.Dock="Bottom" Height="30" FontSize="10"')
text = text.replace('Text="OCR RESULTS" FontSize="13" FontWeight="Bold"', 'Text="OCR RESULTS" FontSize="12" FontWeight="SemiBold"')
text = text.replace('x:Name="OcrOutput" Grid.Row="0"', 'x:Name="OcrOutput" Grid.Row="0" LineHeight="15.6"')
text = text.replace('FontSize="16" Padding="8" SpellCheck.IsEnabled="False"', 'FontSize="12" Padding="8" SpellCheck.IsEnabled="False"')
text = text.replace('x:Name="EditorFontSize" Width="58" Height="28" SelectedIndex="2"', 'x:Name="EditorFontSize" Width="58" Height="28" SelectedIndex="2"')
text = text.replace('<ComboBoxItem Content="12"/><ComboBoxItem Content="14"/><ComboBoxItem Content="16"/><ComboBoxItem Content="18"/><ComboBoxItem Content="20"/><ComboBoxItem Content="24"/>', '<ComboBoxItem Content="10"/><ComboBoxItem Content="11"/><ComboBoxItem Content="12"/><ComboBoxItem Content="13"/><ComboBoxItem Content="14"/><ComboBoxItem Content="16"/><ComboBoxItem Content="18"/><ComboBoxItem Content="20"/><ComboBoxItem Content="24"/>')
text = text.replace('x:Name="DisplayMode" Width="86"', 'x:Name="DisplayMode" Width="112"')
for name in ('ExtractionMode', 'OcrDpi', 'EditorFontSize', 'DisplayMode'):
    text = text.replace('x:Name="' + name + '"', 'x:Name="' + name + '" FontSize="11"')
parts = text.split('</StackPanel>', 1)
if len(parts) == 2:
    head, tail = parts
    tail = re.sub(r'<Button(?=[\s>])(?![^>]*FontSize=)([^>]*)>', lambda m: '<Button FontSize="11"' + m.group(1) + '>', tail)
    text = head + '</StackPanel>' + tail
path.write_text(text, encoding='utf-8')
for name in ('Dark.xaml', 'Light.xaml'):
    path = root / 'Themes' / name
    style = path.read_text(encoding='utf-8')
    style = style.replace('<Style TargetType="ComboBox"><Setter Property="Background"', '<Style TargetType="ComboBox"><Setter Property="FontSize" Value="11"/><Setter Property="Background"')
    style = style.replace('<Style TargetType="ComboBoxItem"><Setter Property="Background"', '<Style TargetType="ComboBoxItem"><Setter Property="FontSize" Value="11"/><Setter Property="Background"')
    style = style.replace('<Style TargetType="TabItem">', '<Style TargetType="TabItem"><Setter Property="FontSize" Value="11"/>')
    path.write_text(style, encoding='utf-8')
