from pathlib import Path
root = Path(__file__).resolve().parents[1] / 'native-wpf' / 'Moss.Native'
for name in ('Dark.xaml', 'Light.xaml'):
    path = root / 'Themes' / name
    text = path.read_text(encoding='utf-8')
    text = text.replace('<Setter Property="Padding" Value="12,6"/><Setter Property="Margin" Value="4"/>', '<Setter Property="Padding" Value="8,4"/><Setter Property="Margin" Value="3"/><Setter Property="FontSize" Value="12"/><Setter Property="HorizontalContentAlignment" Value="Center"/><Setter Property="VerticalContentAlignment" Value="Center"/>')
    text = text.replace('<Setter Property="Padding" Value="10,8"/>', '<Setter Property="Padding" Value="8,4"/>')
    text = text.replace('<ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" RecognizesAccessKey="True"/>', '<ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="{TemplateBinding VerticalContentAlignment}" RecognizesAccessKey="True"/>')
    path.write_text(text, encoding='utf-8')
path = root / 'MainWindow.xaml'
text = path.read_text(encoding='utf-8')
text = text.replace('Height="34" Margin="3,0" Padding="8,3"', 'Height="34" Margin="3,0" Padding="8,4" FontSize="12"')
text = text.replace('Width="16" Height="16" Margin="0,0,8,0"', 'Width="16" Height="16" Margin="0,0,6,0"')
text = text.replace('Content="☰" Height="28" Width="28"', 'Content="☰" Height="28" Width="28" MinWidth="0" Margin="0" Padding="0" FontSize="14"')
text = text.replace('Content="⇤" Width="28" Height="28"', 'Content="⇤" Width="28" Height="28" MinWidth="0" Margin="0" Padding="0" FontSize="14"')
text = text.replace('Content="⛶" Width="28" Height="28"', 'x:Name="MaximizeEditorButton" Content="⛶" Width="28" Height="28" MinWidth="0" Margin="0" Padding="0" FontSize="14"')
text = text.replace('<Border Grid.Column="4" Background=', '<Border x:Name="ResultsPane" Grid.Column="4" Background=')
text = text.replace('Content="⌕" Width="28" Height="28"', 'Content="⌕" Width="28" Height="28" FontSize="14" Padding="0"')
text = text.replace('Content="↶" Width="28" Height="28"', 'Content="↶" Width="28" Height="28" FontSize="14" Padding="0"')
text = text.replace('Content="↷" Width="28" Height="28"', 'Content="↷" Width="28" Height="28" FontSize="14" Padding="0"')
text = text.replace('Grid.Row="1" Margin="0">', 'Grid.Row="1" Margin="0" FontSize="11">')
path.write_text(text, encoding='utf-8')
