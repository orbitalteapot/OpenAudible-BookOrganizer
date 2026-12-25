// Native pickers, for the desktop app only: a browser goes through the server's folders (see PathPicker).

const EXPORT_FILTERS = [{ name: 'Library exports', extensions: ['csv', 'json'] }];

/**
 * Asks for one of the paths in PATH_FIELDS (the export, the source or the destination folder), in a
 * dialog that says which one it is for and opens where `currentPath` is, so fixing one level of a long
 * network path does not mean finding it again from the home folder. Resolves to the chosen path, or
 * null when the user cancels.
 */
export async function choosePath({ noun, kind }, currentPath) {
  const options = {
    title: `Choose the ${noun}`,
    message: `Choose the ${noun}`,
    buttonLabel: kind === 'file' ? 'Use this file' : 'Use this folder',
    defaultPath: currentPath || undefined,
  };
  const api = window.electronAPI;
  const chosen = kind === 'file' ? await api?.openFile({ ...options, filters: EXPORT_FILTERS }) : await api?.openFolder(options);
  return chosen || null;
}
