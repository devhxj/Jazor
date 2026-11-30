export function EnsureDisposableInstance(instance) {
  if (instance == null)
    throw new Error("NullReferenceException: instance is null.");
}
/*jazor:clr-member System.IDisposable.Dispose()*/
export function _6f97d94b6f2e4bc1(instance) {
  EnsureDisposableInstance(instance);
  let key = Reflect.has(instance, "$jazor$Dispose") ? "$jazor$Dispose" : "dispose";
  if (Reflect.has(instance, key)) {
    let dispose = Reflect.get(instance, key);
    Reflect.apply(dispose, instance, []);
  }
}
