from pathlib import Path
root = Path(__file__).resolve().parents[1] / 'native-wpf' / 'Moss.Native'
xaml = root / 'MainWindow.xaml'
text = xaml.read_text(encoding='utf-8')
text = text.replace('Height="40" Margin="4,0" Padding="10,6"', 'Height="34" Margin="3,0" Padding="8,3"')
text = text.replace('Width="17" Height="17"', 'Width="16" Height="16"')
text = text.replace('Width="18" Height="18"', 'Width="16" Height="16"')
text = text.replace('Height="36"', 'Height="28"')
text = text.replace('Width="40" Height="28"', 'Width="28" Height="28"')
text = text.replace('Margin="4"', 'Margin="3"')
text = text.replace('<Button Content="Find" Height="28"', '<Button Content="⌕" Width="28" Height="28" ToolTip="Find next"')
text = text.replace('<Button Content="Undo" Height="28"', '<Button Content="↶" Width="28" Height="28" ToolTip="Undo"')
text = text.replace('<Button Content="Redo" Height="28"', '<Button Content="↷" Width="28" Height="28" ToolTip="Redo"')
text = text.replace('<Button Content="Format Text" Height="28"', '<Button Content="Format" Height="28"')
text = text.replace('<Button Content="Copy Selected" Height="28" Click="CopySelected_Click"/><Button Content="Copy All" Height="28" Click="CopyAll_Click"/>', '<Button Content="Copy ▾" Height="28" Click="CopyAll_Click" ToolTip="Copy all text; right-click for selected text"><Button.ContextMenu><ContextMenu><MenuItem Header="Copy Selected" Click="CopySelected_Click"/><MenuItem Header="Copy All" Click="CopyAll_Click"/></ContextMenu></Button.ContextMenu></Button>')
text = text.replace('<Button Content="Export TXT" Height="28" Click="SaveTxt_Click"/><Button Content="Export MD" Height="28" Click="SaveMarkdown_Click"/>', '<Button Content="Export ▾" Height="28" Click="SaveTxt_Click" ToolTip="Export TXT; right-click for Markdown"><Button.ContextMenu><ContextMenu><MenuItem Header="TXT" Click="SaveTxt_Click"/><MenuItem Header="Markdown" Click="SaveMarkdown_Click"/></ContextMenu></Button.ContextMenu></Button>')
xaml.write_text(text, encoding='utf-8')
for name in ('Dark.xaml', 'Light.xaml'):
    path = root / 'Themes' / name
    style = path.read_text(encoding='utf-8')
    style = style.replace('<Setter Property="MinHeight" Value="36"/>', '<Setter Property="MinHeight" Value="28"/>')
    path.write_text(style, encoding='utf-8')
