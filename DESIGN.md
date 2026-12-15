# Cocorico MD

Interfaz oscura de carbón con el gallo, la marca Cocorico MD y un único acento lavanda #CBAAFF. El texto secundario usa #A5A2AD. La interfaz usa Segoe UI y el editor Markdown usa Consolas.

## Sistema visual

- Espaciado en múltiplos de 8, con 4 para detalles. Todas las páginas tienen un margen de 32.
- Títulos de 24, secciones de 16, cuerpo de 14 y texto de apoyo de 12. Markdown renderizado y demostraciones conservan su escala.
- Controles con radio de 8, menús y paneles con radio de 12. Botones de 34 de alto, con una variante compacta para la barra de estado.
- Segoe MDL2 Assets para iconos de interfaz. Los botones de solo icono tienen nombre accesible y ToolTip.
- Main.xaml define los recursos que comparten XAML y las vistas creadas en C#.

## Estructura

Inicio ofrece creación, importación y acceso a skills recientes. Biblioteca presenta una tabla de ancho completo y reutiliza los controles de búsqueda, filtros y orden de la barra lateral. Inicio, ficha, Descubrir, Probar y Lab centran su contenido con un máximo de 880. El editor ocupa el ancho de su área de trabajo. Cada página coloca el título a la izquierda y su acción principal a la derecha.
