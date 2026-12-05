# WPF-Einstellungen

Die Remote-Übersicht ist ein Expander im Automatisierung-Tab. Die View nutzt AutomationProperties.Name für E2E-Tests und ViewModel-Bindings. Dialoge werden über `IDialogService`/`WpfDialogService` geöffnet; ViewModels werden per DI erzeugt. PasswordBoxen werden wegen fehlender Bindung in Code-behind übertragen. Für den mehrzeiligen PEM-Private-Key ist eine PasswordBox ungeeignet; ein mehrzeiliges Eingabefeld ist erforderlich, ohne lokale Persistenz.
