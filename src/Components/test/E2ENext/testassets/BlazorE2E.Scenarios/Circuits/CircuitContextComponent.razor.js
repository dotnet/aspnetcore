export async function invokeDotNetMethod(dotNetObject) {
  await dotNetObject.invokeMethodAsync('InvokeDotNet');
}
