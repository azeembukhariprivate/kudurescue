// Shared KUDU code: this file comes from kudu-common (https://github.com/azeembukhariprivate/kudu-common).
// Change it there and run its sync script; the build fails when this copy differs from kudu-common.
using System;
using System.Collections.Generic;

namespace Kudurescue.Core
{
    /// <summary>
    /// The words every KUDU app uses (buttons, the shared windows), in each language: English, Malayalam, Hindi,
    /// Spanish, French, Arabic, German, Tamil. An app's own language files can say any of them differently. The credit "Made by Azeem,
    /// with Claude and ♥" stays as it is in every language.
    /// </summary>
    public static class LangCommon
    {
        /// <summary>The languages of the columns below, in order.</summary>
        private static readonly string[] Codes = { "en", "ml", "hi", "es", "fr", "ar", "de", "ta" };

        /// <summary>
        /// Words every app uses (OK, Cancel, Settings...), with their translation in each language, so no app needs
        /// them in its own files.
        /// </summary>
        private static readonly string[][] Rows =
        {
            new[] { "OK", "ശരി", "ठीक है", "Aceptar", "OK", "موافق", "OK", "சரி" },
            new[] { "Cancel", "റദ്ദാക്കുക", "रद्द करें", "Cancelar", "Annuler", "إلغاء", "Abbrechen", "ரத்துசெய்" },
            new[] { "Save", "സേവ് ചെയ്യുക", "सहेजें", "Guardar", "Enregistrer", "حفظ", "Speichern", "சேமி" },
            new[] { "Close", "അടയ്ക്കുക", "बंद करें", "Cerrar", "Fermer", "إغلاق", "Schließen", "மூடு" },
            new[] { "Yes", "അതെ", "हाँ", "Sí", "Oui", "نعم", "Ja", "ஆம்" },
            new[] { "No", "അല്ല", "नहीं", "No", "Non", "لا", "Nein", "இல்லை" },
            new[] { "Open", "തുറക്കുക", "खोलें", "Abrir", "Ouvrir", "فتح", "Öffnen", "திற" },
            new[] { "Open…", "തുറക്കുക…", "खोलें…", "Abrir…", "Ouvrir…", "فتح…", "Öffnen…", "திற…" },
            new[] { "Choose…", "തിരഞ്ഞെടുക്കുക…", "चुनें…", "Elegir…", "Choisir…", "اختيار…", "Wählen…", "தேர்ந்தெடு…" },
            new[] { "Browse…", "തിരയുക…", "ब्राउज़ करें…", "Examinar…", "Parcourir…", "استعراض…", "Durchsuchen…", "உலாவு…" },
            new[] { "Stop", "നിർത്തുക", "रोकें", "Detener", "Arrêter", "إيقاف", "Stopp", "நிறுத்து" },
            new[] { "Start", "തുടങ്ങുക", "शुरू करें", "Iniciar", "Démarrer", "بدء", "Starten", "தொடங்கு" },
            new[] { "Back", "പിന്നോട്ട്", "वापस", "Atrás", "Retour", "رجوع", "Zurück", "பின்செல்" },
            new[] { "Next", "അടുത്തത്", "आगे", "Siguiente", "Suivant", "التالي", "Weiter", "அடுத்து" },
            new[] { "Done", "കഴിഞ്ഞു", "हो गया", "Listo", "Terminé", "تم", "Fertig", "முடிந்தது" },
            new[] { "Delete", "ഇല്ലാതാക്കുക", "हटाएँ", "Eliminar", "Supprimer", "حذف", "Löschen", "நீக்கு" },
            new[] { "Remove", "നീക്കം ചെയ്യുക", "निकालें", "Quitar", "Retirer", "إزالة", "Entfernen", "அகற்று" },
            new[] { "Rename", "പേരുമാറ്റുക", "नाम बदलें", "Cambiar nombre", "Renommer", "إعادة تسمية", "Umbenennen", "பெயர் மாற்று" },
            new[] { "Copy", "പകർത്തുക", "कॉपी करें", "Copiar", "Copier", "نسخ", "Kopieren", "நகலெடு" },
            new[] { "Paste", "ഒട്ടിക്കുക", "चिपकाएँ", "Pegar", "Coller", "لصق", "Einfügen", "ஒட்டு" },
            new[] { "Cut", "മുറിക്കുക", "काटें", "Cortar", "Couper", "قص", "Ausschneiden", "வெட்டு" },
            new[] { "Undo", "പഴയപടിയാക്കുക", "पूर्ववत करें", "Deshacer", "Annuler la frappe", "تراجع", "Rückgängig", "செயல்தவிர்" },
            new[] { "Redo", "വീണ്ടും ചെയ്യുക", "फिर से करें", "Rehacer", "Rétablir", "إعادة", "Wiederholen", "மீண்டும் செய்" },
            new[] { "Select all", "എല്ലാം തിരഞ്ഞെടുക്കുക", "सभी चुनें", "Seleccionar todo", "Tout sélectionner", "تحديد الكل", "Alles auswählen", "அனைத்தையும் தேர்ந்தெடு" },
            new[] { "Search", "തിരയുക", "खोजें", "Buscar", "Rechercher", "بحث", "Suchen", "தேடு" },
            new[] { "Find", "കണ്ടെത്തുക", "ढूँढें", "Buscar", "Rechercher", "بحث", "Suchen", "கண்டுபிடி" },
            new[] { "Refresh", "പുതുക്കുക", "ताज़ा करें", "Actualizar", "Actualiser", "تحديث", "Aktualisieren", "புதுப்பி" },
            new[] { "Export", "എക്സ്പോർട്ട് ചെയ്യുക", "निर्यात करें", "Exportar", "Exporter", "تصدير", "Exportieren", "ஏற்றுமதி செய்" },
            new[] { "Import", "ഇംപോർട്ട് ചെയ്യുക", "आयात करें", "Importar", "Importer", "استيراد", "Importieren", "இறக்கு" },
            new[] { "Print", "പ്രിന്റ് ചെയ്യുക", "प्रिंट करें", "Imprimir", "Imprimer", "طباعة", "Drucken", "அச்சிடு" },
            new[] { "Help", "സഹായം", "सहायता", "Ayuda", "Aide", "مساعدة", "Hilfe", "உதவி" },
            new[] { "Settings", "ക്രമീകരണങ്ങൾ", "सेटिंग्स", "Ajustes", "Paramètres", "الإعدادات", "Einstellungen", "அமைப்புகள்" },
            new[] { "About", "ഈ ആപ്പിനെക്കുറിച്ച്", "इस ऐप के बारे में", "Acerca de", "À propos", "حول", "Info", "பற்றி" },
            new[] { "Language", "ഭാഷ", "भाषा", "Idioma", "Langue", "اللغة", "Sprache", "மொழி" },
            new[] { "The same as Windows", "വിൻഡോസിലേതു പോലെ", "Windows जैसी ही", "El mismo que Windows", "La même que Windows", "نفس لغة Windows", "Wie Windows", "Windows போலவே" },
            new[] { "The language changes the next time you start {0}.", "അടുത്ത തവണ {0} തുറക്കുമ്പോൾ ഭാഷ മാറും.", "अगली बार {0} शुरू करने पर भाषा बदल जाएगी।", "El idioma cambiará la próxima vez que abras {0}.", "La langue changera au prochain démarrage de {0}.", "ستتغير اللغة عند تشغيل {0} في المرة القادمة.", "Die Sprache ändert sich beim nächsten Start von {0}.", "அடுத்த முறை {0}-ஐத் தொடங்கும்போது மொழி மாறும்." },
            new[] { "Appearance", "രൂപം", "रूप", "Apariencia", "Apparence", "المظهر", "Aussehen", "தோற்றம்" },
            new[] { "Theme", "തീം", "थीम", "Tema", "Thème", "السمة", "Design", "தோற்றக் கருப்பொருள்" },
            new[] { "Light", "ഇളം നിറം", "हल्का", "Claro", "Clair", "فاتح", "Hell", "வெளிர்" },
            new[] { "Dark", "ഇരുണ്ട നിറം", "गहरा", "Oscuro", "Sombre", "داكن", "Dunkel", "இருண்ட" },
            new[] { "System", "സിസ്റ്റത്തിലേതു പോലെ", "सिस्टम जैसा", "Sistema", "Système", "النظام", "System", "கணினியைப் போல" },
            new[] { "Updates", "അപ്ഡേറ്റുകൾ", "अपडेट", "Actualizaciones", "Mises à jour", "التحديثات", "Updates", "புதுப்பிப்புகள்" },
            new[] { "Check for updates", "അപ്ഡേറ്റുകൾ പരിശോധിക്കുക", "अपडेट जाँचें", "Buscar actualizaciones", "Rechercher des mises à jour", "البحث عن تحديثات", "Nach Updates suchen", "புதுப்பிப்புகளைச் சரிபார்" },
            new[] { "Version {0}", "പതിപ്പ് {0}", "संस्करण {0}", "Versión {0}", "Version {0}", "الإصدار {0}", "Version {0}", "பதிப்பு {0}" },
            new[] { "Licence", "ലൈസൻസ്", "लाइसेंस", "Licencia", "Licence", "الترخيص", "Lizenz", "உரிமம்" },
            new[] { "Website", "വെബ്സൈറ്റ്", "वेबसाइट", "Sitio web", "Site web", "الموقع", "Website", "இணையதளம்" },
            new[] { "Name", "പേര്", "नाम", "Nombre", "Nom", "الاسم", "Name", "பெயர்" },
            new[] { "Size", "വലുപ്പം", "आकार", "Tamaño", "Taille", "الحجم", "Größe", "அளவு" },
            new[] { "Date", "തീയതി", "तारीख", "Fecha", "Date", "التاريخ", "Datum", "தேதி" },
            new[] { "Type", "തരം", "प्रकार", "Tipo", "Type", "النوع", "Typ", "வகை" },
            new[] { "Folder", "ഫോൾഡർ", "फ़ोल्डर", "Carpeta", "Dossier", "المجلد", "Ordner", "கோப்புறை" },
            new[] { "File", "ഫയൽ", "फ़ाइल", "Archivo", "Fichier", "الملف", "Datei", "கோப்பு" },
            new[] { "Files", "ഫയലുകൾ", "फ़ाइलें", "Archivos", "Fichiers", "الملفات", "Dateien", "கோப்புகள்" },
            new[] { "Folders", "ഫോൾഡറുകൾ", "फ़ोल्डर", "Carpetas", "Dossiers", "المجلدات", "Ordner", "கோப்புறைகள்" },
            new[] { "All files", "എല്ലാ ഫയലുകളും", "सभी फ़ाइलें", "Todos los archivos", "Tous les fichiers", "كل الملفات", "Alle Dateien", "அனைத்துக் கோப்புகளும்" },
            new[] { "Open folder", "ഫോൾഡർ തുറക്കുക", "फ़ोल्डर खोलें", "Abrir carpeta", "Ouvrir le dossier", "فتح المجلد", "Ordner öffnen", "கோப்புறையைத் திற" },
            new[] { "Show in folder", "ഫോൾഡറിൽ കാണിക്കുക", "फ़ोल्डर में दिखाएँ", "Mostrar en la carpeta", "Afficher dans le dossier", "إظهار في المجلد", "Im Ordner zeigen", "கோப்புறையில் காட்டு" },
            new[] { "{0} ran into a problem it couldn't get past, and has to close.", "{0}-ന് മറികടക്കാൻ കഴിയാത്ത ഒരു പ്രശ്നം ഉണ്ടായി; അതിനാൽ അടയ്ക്കേണ്ടിവരുന്നു.", "{0} में ऐसी समस्या आई जिससे वह आगे नहीं बढ़ सका, इसलिए इसे बंद होना पड़ेगा।", "{0} ha encontrado un problema que no ha podido superar y tiene que cerrarse.", "{0} a rencontré un problème qu'il n'a pas pu surmonter et doit se fermer.", "واجه {0} مشكلة لم يستطع تجاوزها، ولا بد من إغلاقه.", "{0} ist auf ein Problem gestoßen, das es nicht lösen konnte, und muss sich schließen.", "{0} கடக்க முடியாத ஒரு சிக்கலைச் சந்தித்தது, மூட வேண்டியுள்ளது." }
        };

        /// <summary>The common words for a language, as English and its counterpart.</summary>
        public static IEnumerable<KeyValuePair<string, string>> For(string code)
        {
            var column = Array.IndexOf(Codes, code);
            if (column <= 0) yield break;
            foreach (var row in Rows)
                if (row.Length > column && row[column].Length > 0)
                    yield return new KeyValuePair<string, string>(row[0], row[column]);
        }
    }
}
