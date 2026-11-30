#include <lean/lean.h>
#include <stdint.h>

void* malloc(size_t size);
void free(void* pointer);
void* memcpy(void* destination, const void* source, size_t size);

#ifdef _WIN32
#define BTOKEN_EXPORT __declspec(dllexport)
#else
#define BTOKEN_EXPORT __attribute__((visibility("default")))
#endif

typedef void (*btoken_hash_fn)(const uint8_t* data, size_t length, uint8_t* hash);
typedef int (*btoken_verify_fn)(const uint8_t* message, size_t lengthMessage, const uint8_t* key, size_t lengthKey,
  const uint8_t* signature, size_t lengthSignature);
typedef int (*btoken_accept_fn)(uint32_t numberNode, const uint8_t* hashState, const uint8_t* hashHeader, uint32_t height,
  uint8_t* hashStateNext);
typedef void (*btoken_install_at_fn)(uint32_t numberNode, const uint8_t* hashHeader, uint32_t height, uint8_t* hashState);

static btoken_hash_fn CallbackSha256;
static btoken_hash_fn CallbackHash160;
static btoken_verify_fn CallbackVerifySignature;
static btoken_accept_fn CallbackAccept;
static btoken_install_at_fn CallbackInstallAt;
static int IsInitialized;

void lean_initialize_runtime_module(void);
lean_object* initialize_BTokenModel_BTokenModel_Native(uint8_t builtin);
lean_object* btoken_lean_call(uint32_t function, lean_obj_arg request);

static lean_obj_res create_byte_array(const uint8_t* bytes, size_t length) {
  lean_object* array = lean_alloc_sarray(1, length, length);
  memcpy(lean_sarray_cptr(array), bytes, length);
  return array;
}

static lean_obj_res hash_with(btoken_hash_fn callback, size_t lengthHash, b_lean_obj_arg data) {
  uint8_t hash[32];
  callback(lean_sarray_cptr(data), lean_sarray_size(data), hash);
  return create_byte_array(hash, lengthHash);
}

LEAN_EXPORT lean_obj_res btoken_sha256(b_lean_obj_arg data) {
  return hash_with(CallbackSha256, 32, data);
}

LEAN_EXPORT lean_obj_res btoken_hash160(b_lean_obj_arg data) {
  return hash_with(CallbackHash160, 20, data);
}

LEAN_EXPORT uint8_t btoken_verify_signature(b_lean_obj_arg message, b_lean_obj_arg key, b_lean_obj_arg signature) {
  return CallbackVerifySignature(
    lean_sarray_cptr(message), lean_sarray_size(message),
    lean_sarray_cptr(key), lean_sarray_size(key),
    lean_sarray_cptr(signature), lean_sarray_size(signature)) != 0;
}

LEAN_EXPORT lean_obj_res btoken_accept(uint32_t numberNode, b_lean_obj_arg hashState, b_lean_obj_arg hashHeader, uint32_t height) {
  uint8_t hashStateNext[32];

  int isAccepted = CallbackAccept(numberNode, lean_sarray_cptr(hashState), lean_sarray_cptr(hashHeader), height, hashStateNext);
  return create_byte_array(hashStateNext, isAccepted ? 32 : 0);
}

LEAN_EXPORT lean_obj_res btoken_install_at(uint32_t numberNode, b_lean_obj_arg hashHeader, uint32_t height) {
  uint8_t hashState[32];
  CallbackInstallAt(numberNode, lean_sarray_cptr(hashHeader), height, hashState);
  return create_byte_array(hashState, 32);
}

BTOKEN_EXPORT int btoken_initialize(btoken_hash_fn sha256, btoken_hash_fn hash160, btoken_verify_fn verifySignature,
  btoken_accept_fn accept, btoken_install_at_fn installAt) {
  CallbackSha256 = sha256;
  CallbackHash160 = hash160;
  CallbackVerifySignature = verifySignature;
  CallbackAccept = accept;
  CallbackInstallAt = installAt;

  if (IsInitialized)
    return 0;

  lean_initialize_runtime_module();

  lean_object* result = initialize_BTokenModel_BTokenModel_Native(1);

  if (!lean_io_result_is_ok(result)) {
    lean_io_result_show_error(result);
    lean_dec_ref(result);
    return 1;
  }

  lean_dec_ref(result);
  lean_io_mark_end_initialization();
  IsInitialized = 1;

  return 0;
}

BTOKEN_EXPORT int btoken_call(uint32_t function, const uint8_t* request, size_t lengthRequest, uint8_t** response,
  size_t* lengthResponse) {
  lean_object* arrayResponse = lean_io_result_take_value(btoken_lean_call(function, create_byte_array(request, lengthRequest)));

  *lengthResponse = lean_sarray_size(arrayResponse);
  *response = malloc(*lengthResponse > 0 ? *lengthResponse : 1);
  memcpy(*response, lean_sarray_cptr(arrayResponse), *lengthResponse);

  lean_dec_ref(arrayResponse);

  return 0;
}

BTOKEN_EXPORT void btoken_free(uint8_t* response) {
  free(response);
}
