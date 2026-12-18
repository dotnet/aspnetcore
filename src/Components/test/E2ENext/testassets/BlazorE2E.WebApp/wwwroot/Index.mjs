// Imported by its human readable name in the ResourceCollection scenario: shows the URL that the import map resolved.
var element = document.createElement('p');
element.id = 'js-module';
element.innerHTML = import.meta.url;
document.getElementById('import-module').after(element);
