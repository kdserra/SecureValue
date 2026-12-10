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
