export function EnsureDisposableInstance(instance) {
  if (instance == null)
    throw new Error("NullReferenceException: instance is null.");
}
/*jazor:clr-member System.IAsyncDisposable.DisposeAsync()*/
export function _d17f7fbf9eb14eef(instance) {
  EnsureDisposableInstance(instance);
  let key = Reflect.has(instance, "$jazor$DisposeAsync") ? "$jazor$DisposeAsync" : "disposeAsync";
  if (Reflect.has(instance, key)) {
    let disposeAsync = Reflect.get(instance, key);
    let result = Reflect.apply(disposeAsync, instance, []);
    return Promise.resolve(result);
  }
  return Promise.resolve();
}
