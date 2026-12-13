from pathlib import Path

root = Path(__file__).resolve().parents[1] / 'native-wpf' / 'Moss.Native'
old_start = '<Style TargetType="TabControl">'
new = ''' <Style TargetType="TabControl">
  <Setter Property="Background" Value="{DynamicResource PanelBackground}"/>
  <Setter Property="Foreground" Value="{DynamicResource ForegroundBrush}"/>
  <Setter Property="BorderBrush" Value="{DynamicResource BorderBrush}"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TabControl">
   <Grid KeyboardNavigation.TabNavigation="Local"><Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/></Grid.RowDefinitions>
    <TabPanel Grid.Row="0" IsItemsHost="True" Background="{TemplateBinding Background}"/>
    <Border Grid.Row="1" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="0,1,0,0">
     <ContentPresenter x:Name="PART_SelectedContentHost" ContentSource="SelectedContent" Margin="0"/>
    </Border>
   </Grid>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="TabItem">
  <Setter Property="Foreground" Value="{DynamicResource ForegroundBrush}"/>
  <Setter Property="Background" Value="{DynamicResource ButtonBackground}"/>
  <Setter Property="BorderBrush" Value="{DynamicResource BorderBrush}"/>
  <Setter Property="Padding" Value="10,5"/>
  <Setter Property="MinHeight" Value="32"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TabItem">
   <Border x:Name="TabSurface" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" Padding="{TemplateBinding Padding}" Margin="0,0,2,0" CornerRadius="4,4,0,0">
    <ContentPresenter ContentSource="Header" HorizontalAlignment="Center" VerticalAlignment="Center" RecognizesAccessKey="True"/>
   </Border>
   <ControlTemplate.Triggers>
    <Trigger Property="IsSelected" Value="True"><Setter TargetName="TabSurface" Property="Background" Value="{DynamicResource AccentBrush}"/><Setter Property="Foreground" Value="{DynamicResource PrimaryForeground}"/></Trigger>
    <MultiTrigger><MultiTrigger.Conditions><Condition Property="IsMouseOver" Value="True"/><Condition Property="IsSelected" Value="False"/></MultiTrigger.Conditions><Setter TargetName="TabSurface" Property="Background" Value="{DynamicResource ButtonHover}"/></MultiTrigger>
    <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="TabSurface" Property="BorderBrush" Value="{DynamicResource AccentBrush}"/><Setter TargetName="TabSurface" Property="BorderThickness" Value="2"/></Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter TargetName="TabSurface" Property="Opacity" Value="0.5"/><Setter Property="Foreground" Value="{DynamicResource DisabledBrush}"/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>'''
for name in ('Dark.xaml', 'Light.xaml'):
    path = root / 'Themes' / name
    text = path.read_text(encoding='utf-8')
    start = text.index(old_start)
    end = text.index('\n', start)
    path.write_text(text[:start] + new + text[end:], encoding='utf-8')
