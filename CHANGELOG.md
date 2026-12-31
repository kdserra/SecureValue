## [v3.3.0](https://github.com/kdserra/SecureValue/compare/v3.2.0...v3.3.0) (2026-12-31)

### Features

* add support for immutable reads ([d28461f](https://github.com/kdserra/SecureValue/commit/d28461fe5e5c97cd849460d33b423b8f6269ede3))
* promote to release ([1bc6d5a](https://github.com/kdserra/SecureValue/commit/1bc6d5a50f73765b0c78f7bc7d21d65b8a520059))

## [v3.2.0](https://github.com/kdserra/SecureValue/compare/v3.1.5...v3.2.0) (2026-12-17)

### Features

* standardize versioning ([969aeb2](https://github.com/kdserra/SecureValue/commit/969aeb2440823d41f675412486cd50c7a570e033))

## [v3.1.5](https://github.com/kdserra/SecureValue/compare/v3.1.4...v3.1.5) (2026-12-17)

### Bug Fixes

* minor regressions, increase reliability, add tests ([f1e113e](https://github.com/kdserra/SecureValue/commit/f1e113e8d1c5f9751e13b8901ffb0ef971a1f40b))

### Performance Improvements

* optimize encryption, authentication and serialization hot paths ([e1b5ef1](https://github.com/kdserra/SecureValue/commit/e1b5ef125932b0ee85eea8e1dd188417a3de50a4))
* optimize runtime, serialization and Unity drawers ([63992e7](https://github.com/kdserra/SecureValue/commit/63992e72fbe951557e41f6f1abec3ec4a057794c))

  - Reduce redundant key generation during encryption.
  - Optimize string serialization and deserialization.
  - Improve Unity performance through aggressive inlining.
  - Reduce unnecessary memory allocations.
  - Existing serialized data remains fully compatible.

  Performance Comparison Benchmarks

  Unity Editor - Mono
  | Operation | Before | After | Time reduction |
  |---|---:|---:|---:|
  | WriteInt | 64.6 ns | 64.0 ns | 0.9% |
  | ReadInt | 23.5 ns | 21.3 ns | **9.4%** |
  | WriteFloat | 67.1 ns | 68.7 ns | 2.4% |
  | ReadFloat | 39.5 ns | 35.9 ns | **9.1%** |
  | WriteString | 826.3 ns | 709.7 ns | **14.1%** |
  | ReadString | 467.8 ns | 431.3 ns | **7.8%** |

  IL2CPP - Windows x64
  | Operation | Before | After | Time reduction |
  |---|---:|---:|---:|
  | WriteInt | 87.3 ns | 69.8 ns | **20.0%** |
  | ReadInt | 30.8 ns | 24.5 ns | **20.5%** |
  | WriteFloat | 85.7 ns | 69.7 ns | **18.7%** |
  | ReadFloat | 31.2 ns | 24.5 ns | **21.5%** |
  | WriteString | 666.9 ns | 581.6 ns | **12.8%** |
  | ReadString | 378.0 ns | 359.3 ns | **4.9%** |

  .NET 10 results
  | Operation | Before | After | Time reduction |
  |---|---:|---:|---:|
  | Int read | 16.05 ns | 13.45 ns | **16.2%** |
  | Float read | 17.85 ns | 15.15 ns | **15.1%** |
  | GUID round trip | 104.15 ns | 87.95 ns | **15.6%** |
  | Short string equality | 183.75 ns | 131.2 ns | **28.6%** |
  | Short string hash | 93.55 ns | 69.85 ns | **25.3%** |
  | BigInteger write | 229.5 ns | 170.3 ns | **25.8%** |
  Primitive writes were approximately unchanged on .NET 10.

  Managed allocations
  | Operation | Before | After |
  |---|---:|---:|
  | Short string equality | 96 B | **0 B** |
  | Short string hash | 48 B | **0 B** |
  | 257-character string equality | 1,072 B | **0 B** |
  | Short string serialization | 560 B | **176 B** |
  | 257-character string serialization | 3,536 B | **1,168 B** |
  | BigInteger write | 256 B | **128 B** |
  | BigInteger serialization | 648 B | **200 B** |
* optimize runtime, serialization and Unity drawers ([ec90dbc](https://github.com/kdserra/SecureValue/commit/ec90dbc43f5f472b66955749c6b7f12ae1a14422))
* optimize serialization, strings and 128-bit wrappers ([b78cff5](https://github.com/kdserra/SecureValue/commit/b78cff5e987e4eb259fdf480b8e25e15f9bbc079))

  Optimizations

  - Direct authenticated deserialization without intermediate arrays.
  - Span-based string concatenation with securely cleared temporary buffers.
  - Direct string hashing using the existing hash algorithm.
  - Generated inline string decoding.
  - Optimized GUID bit conversion.
  - Faster 128-bit encryption wrapper reads and default-value handling.
  - Pooled large BigInteger write and recovery buffers.
  - Paired authentication during serialization.
  - Optimized UTF-16 processing and Unity vector conversions.
  - Existing serialized data remains fully compatible.

  Performance improvements
  Each percentage represents the reduction in execution time.

  | Operation | .NET | Unity Editor | IL2CPP |
  |---|---:|---:|---:|
  | Load string, 7 chars | 21.6% | **56.2%** | **66.9%** |
  | Load string, 16 chars | 18.9% | **51.4%** | **66.4%** |
  | Load string, 43 chars | 6.9% | 26.4% | 32.4% |
  | String concatenation, 7+7 | 2.9% | **45.2%** | **49.6%** |
  | String hashing, 7 chars | 29.7% | **60.6%** | **45.0%** |
  | String hashing, 43 chars | 17.6% | 36.2% | 31.9% |
  | GUID read | 10.4% | **51.9%** | **43.4%** |
  | Unassigned GUID read | **75.5%** | **81.6%** | **87.9%** |
  | BigInteger load, 256 bits | 6.3% | 29.1% | 36.8% |
  | BigInteger write, 8,192 bits | 4.3% | 7.7% | 18.4% |

  Allocation improvements
  Measured on .NET 10.

  | Operation | Before | After | Reduction |
  |---|---:|---:|---:|
  | Load string, 7 chars | 256 B | 0 B | **100%** |
  | Load string, 16 chars | 320 B | 0 B | **100%** |
  | Load string, 43 chars | 544 B | 224 B | 59% |
  | Load string, 1,024 chars | 8,384 B | 4,144 B | 51% |
  | Concatenate 7+7 chars | 136 B | 0 B | **100%** |
  | Concatenate 43+43 chars | 824 B | 400 B | 51% |
  | BigInteger load, 256 bits | 352 B | 128 B | 64% |
  | BigInteger write, 8,192 bits | 3,168 B | 2,112 B | 33% |

## [3.1.4](https://github.com/kdserra/SecureValue/compare/v3.1.3...v3.1.4) (2026-12-10)

### Bug Fixes

* serialization corpus warning from api ([287178e](https://github.com/kdserra/SecureValue/commit/287178ed1f5321dfca4ab4a7a0c1af54bd67f7ee))

## [3.1.3](https://github.com/kdserra/SecureValue/compare/v3.1.2...v3.1.3) (2026-12-10)

### Bug Fixes

* interrupted reset init ([e5d7ca6](https://github.com/kdserra/SecureValue/commit/e5d7ca6c99363af7b4f2acc8a6c9f3f19008b1ef))

## [3.1.2](https://github.com/kdserra/SecureValue/compare/v3.1.1...v3.1.2) (2026-12-10)

### Bug Fixes

* align Unity equality and repair release retries ([b3f1597](https://github.com/kdserra/SecureValue/commit/b3f15977e2b39039db70f22a3ffc590e4fdd1c57))
* check narrowing casts and validate release artifacts ([5036799](https://github.com/kdserra/SecureValue/commit/503679979dcecb8e09c56e5fc5b69b6b79ddc929))
* correct Unity drawer layout and NaN equality ([d68a911](https://github.com/kdserra/SecureValue/commit/d68a9112142cd8c2a40a214cd900c63c5ab789e6))
* empty string read, vector eq, BigInt byte order ([28234a1](https://github.com/kdserra/SecureValue/commit/28234a1cbe9821b705f214ac7e0119021056083d))
* equality, value restoration, inspector edits ([4f55b3a](https://github.com/kdserra/SecureValue/commit/4f55b3a1da262238b476dbeefed52700c0e7a3a3))
* handle invalid values and concurrent subs ([4dcb858](https://github.com/kdserra/SecureValue/commit/4dcb85801a17b5e28f2dc21dd3d5f6c3ce508318))
* isolate persistence tests and correct numeric conversions ([7eb73e8](https://github.com/kdserra/SecureValue/commit/7eb73e88aa68d3933289479872f2f3ff282f5563))
* multi-edit, invalid saves, null comparisons ([778eeb7](https://github.com/kdserra/SecureValue/commit/778eeb7cacca72436b9068d98c340ed2f2ae6080))
* NaN lookups, string comparison, Unity exports ([d82b238](https://github.com/kdserra/SecureValue/commit/d82b2382f4e2f6a8dd92a3a23bfa88303074ac8c))
* notifier startup and decimal mixed values ([a6e3357](https://github.com/kdserra/SecureValue/commit/a6e3357365a361bb609de0c964f3d56f5c786799))
* release tooling and inline runtime helpers ([b813e1f](https://github.com/kdserra/SecureValue/commit/b813e1f60f96d07b7d1a7ce8bc4f4e1622815aff))
* restore Unity 2021 compatibility and clean stale wrappers ([90c0f2b](https://github.com/kdserra/SecureValue/commit/90c0f2b133f41bb5537d6e0d0a6924582bda8d59))
* Unity value precision and span parsing ([5b2d941](https://github.com/kdserra/SecureValue/commit/5b2d94175d758eebb1a1bd1109e242d55d1ddfd7))
* **unity:** Support nested inspector fields ([69b3819](https://github.com/kdserra/SecureValue/commit/69b381929abff2cf213c0e51d7cd761562149431))
* validate saves and fix ci publish ([b340aef](https://github.com/kdserra/SecureValue/commit/b340aefe110fec1ac87f22175d077e59a0f52cd6))
* validate saves and preserve Unity installs ([128c0e6](https://github.com/kdserra/SecureValue/commit/128c0e6643ca603b90b651c3b42e751b64e4ad5d))

## [3.1.1](https://github.com/kdserra/SecureValue/compare/v3.1.0...v3.1.1) (2026-10-13)

### Bug Fixes

* stale tests ([52cff4a](https://github.com/kdserra/SecureValue/commit/52cff4a58298f924ec0bf34d7208fc78372d259a))

## [3.1.0](https://github.com/kdserra/SecureValue/compare/v3.0.1...v3.1.0) (2026-10-13)

### Features

* add bulk conversion utilities ([8a46f71](https://github.com/kdserra/SecureValue/commit/8a46f714a32eea37490a5b06d0d35ff82f381880))

## [3.0.1](https://github.com/kdserra/SecureValue/compare/v3.0.0...v3.0.1) (2026-10-13)

### Bug Fixes

* unity import error ([f905264](https://github.com/kdserra/SecureValue/commit/f905264494173b34a8b3a1a574e6f25c92deb1d3))

## [3.0.0](https://github.com/kdserra/SecureValue/compare/v2.3.0...v3.0.0) (2026-10-13)

### ⚠ BREAKING CHANGES

* SecureString emits non-nullable by default

### Features

* SecureString emits non-nullable by default ([1d9f1a3](https://github.com/kdserra/SecureValue/commit/1d9f1a30f40691a82bc0ea8016317e6bfd06dae4))

## [2.3.0](https://github.com/kdserra/SecureValue/compare/v2.2.0...v2.3.0) (2026-10-13)

### Features

* add domain salt ([2f9fd77](https://github.com/kdserra/SecureValue/commit/2f9fd777802e748051f1f67e2e19ce94faea3311))
* use mac to store detection state ([cbe9f88](https://github.com/kdserra/SecureValue/commit/cbe9f88c94a4076f551be07a6d6fee521f0e7412))

## [2.2.0](https://github.com/kdserra/SecureValue/compare/v2.1.0...v2.2.0) (2026-10-10)

### Features

* add `SECUREVALUE` preprocessor define ([516581e](https://github.com/kdserra/SecureValue/commit/516581e3e5775e5fd982ae3a1ed9577dd51b127e))
* add more explicit conversions ([8cbc210](https://github.com/kdserra/SecureValue/commit/8cbc210f559f39998f39c54992bbec0cbcf35567))
* explicit conversions for SecureBigInteger ([67b7fb8](https://github.com/kdserra/SecureValue/commit/67b7fb8dcdb774327d89ce26046a7e02e9175512))

### Bug Fixes

* nullability warning [skip ci] ([afe4dc1](https://github.com/kdserra/SecureValue/commit/afe4dc149eab8989cc2a16b49aeb90820fedd5f5))

## [2.1.0](https://github.com/kdserra/SecureValue/compare/v2.0.0...v2.1.0) (2026-10-10)

### Features

* add more supported operators for BigInteger ([3700ee4](https://github.com/kdserra/SecureValue/commit/3700ee4b301d533569e8ac71e2e7e8361ed65ee2))

## [2.0.0](https://github.com/kdserra/SecureValue/compare/v1.2.0...v2.0.0) (2026-10-10)

### ⚠ BREAKING CHANGES

* stronger mac verification for strings

### Features

* add Reset to demo ([841d482](https://github.com/kdserra/SecureValue/commit/841d482e9ce30527b5e638913bccf87d0d01f206))
* add string length validation ([30981ca](https://github.com/kdserra/SecureValue/commit/30981ca82badc59bf3948370e2957d6bd83c27c2))
* benchmark notifies when it begins ([a5054a0](https://github.com/kdserra/SecureValue/commit/a5054a008d58f8d6b10f0408fa3351817d187e2d))
* FillWithRandomValues to demo ([3b5221c](https://github.com/kdserra/SecureValue/commit/3b5221c3594e191664b501e5f1493f8cfd891b7e))
* stronger mac verification for strings ([9e99c6a](https://github.com/kdserra/SecureValue/commit/9e99c6ab366d5e2d4ac88e5d48f0ba883d489509))
* thread unique salts ([343e944](https://github.com/kdserra/SecureValue/commit/343e944a128b97aea196f6c728f3c4a7a941e112))
* write benchmark results as 1 log msg ([3b95fa0](https://github.com/kdserra/SecureValue/commit/3b95fa08d6b34f810a9ba460a2718ad6af0cc4db))

### Bug Fixes

* add missed aggressive inlinings ([4edeb75](https://github.com/kdserra/SecureValue/commit/4edeb75bf93f95030d166520877e77e7d863cb0b))
* nullability warnings ([3f77e15](https://github.com/kdserra/SecureValue/commit/3f77e155d291122d6b9d71b8322d1b0eef0ec9e1))

# [1.2.0](https://github.com/kdserra/SecureValue/compare/v1.1.0...v1.2.0) (2026-10-09)


### Features

- add support for default init values ([06ab1a6](https://github.com/kdserra/SecureValue/commit/06ab1a645626892bd82a96eebe67be05db263298))
* add ISecureValue<T> ([f1e8237](https://github.com/kdserra/SecureValue/commit/f1e82375de145759859e0b1358a1e38b8442197d))


### Performance Improvements

* add mac benchmark ([b02895d](https://github.com/kdserra/SecureValue/commit/b02895d7abe05be7ae4b8371b2a9a3dcf90022d8))
* add param type benchmark ([6386d33](https://github.com/kdserra/SecureValue/commit/6386d33dc4dfdc75edf29d4e2f6e7dcc7db8c3bc))

# [1.1.0](https://github.com/kdserra/SecureValue/compare/v1.0.2...v1.1.0) (2026-10-08)


### Features

* run & add benchmark artifacts per release ([85972fa](https://github.com/kdserra/SecureValue/commit/85972fad5ef037d3b78f418e21e5292e7ac9385b))

## [1.0.2](https://github.com/kdserra/SecureValue/compare/v1.0.1...v1.0.2) (2026-10-08)


### Bug Fixes

* package listing formatting ([83d25f1](https://github.com/kdserra/SecureValue/commit/83d25f1c4a70dc1afcf3486fa27f044c6b023cad))

## [1.0.1](https://github.com/kdserra/SecureValue/compare/v1.0.0...v1.0.1) (2026-10-08)


### Bug Fixes

* double initialization ([db82625](https://github.com/kdserra/SecureValue/commit/db8262539a8027bbf4829c09b7c7c5978a3b02c6))

# 1.0.0 (2026-10-06)


### Features

* Initial release ([0385a8c](https://github.com/kdserra/SecureValue/commit/0385a8c3c1b5becc53183db144abeb3d8a02c930))
