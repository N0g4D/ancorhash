/** Hands a file to the visitor to save, under its name. Nothing is sent anywhere: the file is made in the browser. */
export function download(file: File): void {
  const url = URL.createObjectURL(file)
  const link = document.createElement('a')
  link.href = url
  link.download = file.name
  link.click()
  // The browser reads the URL after the click returns: it is let go a little later.
  setTimeout(() => URL.revokeObjectURL(url), 60_000)
}
