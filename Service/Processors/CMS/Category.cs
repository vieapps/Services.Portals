#region Related components
using System;
using System.Linq;
using System.Dynamic;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Concurrent;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using net.vieapps.Components.Repository;
using net.vieapps.Components.Security;
using net.vieapps.Components.Utility;
using net.vieapps.Services.Portals.Exceptions;
#endregion

namespace net.vieapps.Services.Portals
{
	public static class CategoryProcessor
	{
		internal static ConcurrentDictionary<string, Category> Categories { get; } = new ConcurrentDictionary<string, Category>(StringComparer.OrdinalIgnoreCase);

		internal static ConcurrentDictionary<AliasKey, Category> CategoriesByAlias { get; } = new ConcurrentDictionary<AliasKey, Category>();

		internal static HashSet<string> ExcludedAliases { get; } = (UtilityService.GetAppSetting("Portals:ExcludedAliases", "") + ",All,Feed,Feeds,Atom,Rss").ToLower().ToHashSet();

		internal static HashSet<string> ExtraProperties { get; } = "PrimaryContentID,Notifications,EmailSettings".ToHashSet();

		public static Category CreateCategory(this ExpandoObject data, string excluded = null, Action<Category> onCompleted = null)
			=> Category.CreateInstance(data, excluded?.ToHashSet(), category =>
			{
				category.Compute();
				category.Alias = (string.IsNullOrWhiteSpace(category.Alias) ? category.Title : category.Alias).NormalizeAlias();
				category.NormalizeExtras();
				onCompleted?.Invoke(category);
			});

		public static Category Update(this Category category, ExpandoObject data, string excluded = null, Action<Category> onCompleted = null)
			=> category.Fill(data, excluded, "Description,DesktopID,SpecifiedURI,Notes", _ =>
			{
				category.Compute();
				category.Alias = category.Alias?.NormalizeAlias();
				category.NormalizeExtras();
				onCompleted?.Invoke(category);
			});

		internal static Category Set(this Category category, bool clear = false, bool updateCache = false, string oldAlias = null)
		{
			if (category == null)
				return null;

			var id = category.ID;
			var title = category.Title;
			if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(title))
				return category;

			if (clear)
				category.Remove();

			if (updateCache)
				Utility.Cache.SetAsync(category).Execute();

			CategoryProcessor.Categories[id] = category;

			var repositoryEntityID = category.RepositoryEntityID;
			var alias = category.Alias;
			var key = repositoryEntityID.GetCategoryAliasKey(alias);

			CategoryProcessor.CategoriesByAlias[key] = category;
			Utility.NotRecognizedAliases.Remove(key);

			if (!string.IsNullOrWhiteSpace(oldAlias) && !oldAlias.IsEquals(alias))
			{
				var oldKey = repositoryEntityID.GetCategoryAliasKey(oldAlias);
				CategoryProcessor.CategoriesByAlias.Remove(oldKey);
				Utility.NotRecognizedAliases.Remove(oldKey);
			}

			return category;
		}

		internal static async Task<Category> SetAsync(this Category category, bool clear = false, bool updateCache = false, CancellationToken cancellationToken = default, string oldAlias = null)
		{
			category?.Set(clear, false, oldAlias);
			await (updateCache && category != null && !string.IsNullOrWhiteSpace(category.ID) && !string.IsNullOrWhiteSpace(category.Title) ? Utility.Cache.SetAsync(category, cancellationToken) : Task.CompletedTask).ConfigureAwait(false);
			return category;
		}

		internal static Category Remove(this Category category)
			=> (category?.ID ?? "").RemoveCategory();

		internal static Category RemoveCategory(this string id)
		{
			if (!string.IsNullOrWhiteSpace(id) && CategoryProcessor.Categories.TryRemove(id, out var category) && category != null)
			{
				CategoryProcessor.CategoriesByAlias.Remove(category.RepositoryEntityID.GetCategoryAliasKey(category.Alias));
				return category;
			}
			return null;
		}

		public static Category GetCategoryByID(this string id, bool force = false, bool fetchRepository = true)
			=> string.IsNullOrWhiteSpace(id)
				? null
				: !force && CategoryProcessor.Categories.TryGetValue(id, out var category)
					? category
					: fetchRepository ? Category.Get(id, !force && Utility.IsCacheAvailable())?.Set() : null;

		public static async Task<Category> GetCategoryByIDAsync(this string id, CancellationToken cancellationToken = default, bool force = false)
			=> (id ?? "").GetCategoryByID(force, false) ?? (await Category.GetAsync(id, !force && Utility.IsCacheAvailable(), cancellationToken).ConfigureAwait(false))?.Set();

		public static Category GetCategoryByAlias(this string repositoryEntityID, string alias, bool fetchRepository = true)
		{
			if (string.IsNullOrWhiteSpace(repositoryEntityID) || string.IsNullOrWhiteSpace(alias))
				return null;

			var key = repositoryEntityID.GetCategoryAliasKey(alias);
			if (Utility.NotRecognizedAliases.Contains(key))
				return null;

			if ((!CategoryProcessor.CategoriesByAlias.TryGetValue(key, out var category) || category == null) && fetchRepository)
			{
				category = Category.Get(Filters<Category>.And(Filters<Category>.Equals("RepositoryEntityID", repositoryEntityID), Filters<Category>.Equals("Alias", alias.NormalizeAlias())), null, repositoryEntityID)?.Set();
				if (category == null)
					Utility.NotRecognizedAliases.Add(key);
			}

			return category;
		}

		public static async Task<Category> GetCategoryByAliasAsync(this string repositoryEntityID, string alias, CancellationToken cancellationToken = default)
		{
			if (string.IsNullOrWhiteSpace(repositoryEntityID) || string.IsNullOrWhiteSpace(alias))
				return null;

			var key = repositoryEntityID.GetCategoryAliasKey(alias);
			if (Utility.NotRecognizedAliases.Contains(key))
				return null;

			var category = repositoryEntityID.GetCategoryByAlias(alias, false) ?? (await Category.GetAsync(Filters<Category>.And(Filters<Category>.Equals("RepositoryEntityID", repositoryEntityID), Filters<Category>.Equals("Alias", alias.NormalizeAlias())), null, repositoryEntityID, cancellationToken).ConfigureAwait(false))?.Set();
			if (category == null)
				Utility.NotRecognizedAliases.Add(key);

			return category;
		}

		public static IFilterBy<Category> GetCategoriesFilter(string systemID, string repositoryID = null, string repositoryEntityID = null, string parentID = null, Action<FilterBys<Category>> onCompleted = null)
		{
			var filter = Filters<Category>.And();
			if (!string.IsNullOrWhiteSpace(systemID))
				filter.Add(Filters<Category>.Equals("SystemID", systemID));
			if (!string.IsNullOrWhiteSpace(repositoryID))
				filter.Add(Filters<Category>.Equals("RepositoryID", repositoryID));
			if (!string.IsNullOrWhiteSpace(repositoryEntityID))
				filter.Add(Filters<Category>.Equals("RepositoryEntityID", repositoryEntityID));
			filter.Add(string.IsNullOrWhiteSpace(parentID) ? Filters<Category>.IsNull("ParentID") : Filters<Category>.Equals("ParentID", parentID));
			onCompleted?.Invoke(filter);
			return filter;
		}

		public static List<Category> FindCategories(this string systemID, string repositoryID = null, string repositoryEntityID = null, string parentID = null, bool processCache = true, bool updateCache = false)
		{
			if (string.IsNullOrWhiteSpace(systemID))
				return [];

			var filter = CategoryProcessor.GetCategoriesFilter(systemID, repositoryID, repositoryEntityID, parentID);
			var sort = Sorts<Category>.Ascending("OrderIndex").ThenByAscending("Title");
			var categories = Category.Find(filter, sort, processCache && Utility.IsCacheAvailable(), Extensions.GetCacheKey(filter, sort));

			categories.ForEach(category => category.Set(false, updateCache));
			return categories;
		}

		public static async Task<List<Category>> FindCategoriesAsync(this string systemID, string repositoryID = null, string repositoryEntityID = null, string parentID = null, bool processCache = true, CancellationToken cancellationToken = default, bool updateCache = false)
		{
			if (string.IsNullOrWhiteSpace(systemID))
				return [];

			var filter = CategoryProcessor.GetCategoriesFilter(systemID, repositoryID, repositoryEntityID, parentID);
			var sort = Sorts<Category>.Ascending("OrderIndex").ThenByAscending("Title");
			var categories = await Category.FindAsync(filter, sort, processCache && Utility.IsCacheAvailable(), Extensions.GetCacheKey(filter, sort), cancellationToken).ConfigureAwait(false);

			categories.ForEach(category => category.Set(false, updateCache));
			return categories;
		}

		internal static async Task<int> GetLastOrderIndexAsync(string systemID, string repositoryID = null, string repositoryEntityID = null, string parentID = null, CancellationToken cancellationToken = default)
		{
			var categories = await systemID.FindCategoriesAsync(repositoryID, repositoryEntityID, parentID, Utility.IsCacheAvailable(), cancellationToken).ConfigureAwait(false);
			return categories != null && categories.Count > 0 ? categories.Last().OrderIndex : -1;
		}

		internal static async Task ProcessInterCommunicateMessageOfCategoryAsync(this CommunicateMessage message, CancellationToken cancellationToken = default)
		{
			if (message.Type.IsEndsWith("#Create") || message.Type.IsEndsWith("#Update"))
			{
				var oldAlias = message.Type.IsEndsWith("#Update") ? message.Data.Get("ID", "").GetCategoryByID(false, false)?.Alias : null;
				var category = message.Data.ToExpandoObject().CreateCategory();
				await category.FindChildrenAsync(cancellationToken, false).ConfigureAwait(false);
				category.Set(true, false, oldAlias);
			}
			else if (message.Type.IsEndsWith("#Delete"))
				message.Data.ToExpandoObject().CreateCategory().Remove();
		}

		internal static async Task<Category> RefreshAsync(this Category category, bool force, CancellationToken cancellationToken, bool reloadChildren = true, bool sendCommunicatingMessage = true, bool reloadWebpages = false, bool writeLogs = false, string correlationID = null, string message = null)
		{
			if (force)
			{
				await category.ContentType.ReUpdate().RefreshAsync(cancellationToken).ConfigureAwait(false);
				await category.Module.ReUpdate().RefreshAsync(cancellationToken, false).ConfigureAwait(false);
				await category.Organization.ReUpdate().RefreshAsync(cancellationToken, false).ConfigureAwait(false);
				await Utility.Cache.RemoveAsync(reloadChildren ? category.ReUpdate() : category, cancellationToken).ConfigureAwait(false);
				category = await (category.Remove() ?? category).ID.GetCategoryByIDAsync(cancellationToken, true).ConfigureAwait(false);
			}

			var doMore = force || reloadChildren || category._childrenIDs == null;
			if (doMore)
			{
				category._childrenIDs = null;
				category.FindChildren(false, await category.SystemID.FindCategoriesAsync(category.RepositoryID, category.RepositoryEntityID, category.ID, false, cancellationToken, doMore).ConfigureAwait(false) ?? []);
			}

			if (sendCommunicatingMessage)
				new CommunicateMessage(ServiceBase.ServiceComponent.ServiceName)
				{
					Type = $"{category.GetObjectName()}#Update",
					Data = category.ToJson(),
					ExcludedNodeID = Utility.NodeID
				}.Send();

			category.RebuildCacheAsync(reloadWebpages, correlationID, writeLogs, Utility.CancellationToken).Execute(ex => Utility.WriteErrorAsync(ex, $"Error occurred while rebuilding cache of '{category.Title}' [ID: {category.ID}] => {ex.Message}", "Caches", correlationID));
			return category.Set(false, doMore);
		}

		internal static async Task ClearRelatedCacheAsync(this Category category, CancellationToken cancellationToken = default, string correlationID = null, bool clearDataCache = true, bool clearHtmlCache = true, bool doRefresh = true, bool writeLogs = false)
		{
			var (dataCacheKeys, htmlCacheKeys) = await category.GetCacheKeysAsync(clearDataCache, clearHtmlCache, cancellationToken).ConfigureAwait(false);
			var cacheKeys = (clearDataCache ? dataCacheKeys : []).Concat(clearHtmlCache ? htmlCacheKeys : []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			writeLogs = writeLogs || Utility.IsCacheLogEnabled;
			await Task.WhenAll
			(
				Utility.Cache.RemoveAsync(cacheKeys, cancellationToken),
				writeLogs
					? Utility.WriteLogAsync(correlationID, $"Clear related cache of a CMS.Category [{category.Title} - ID: {category.ID}]\n\rTotal: {cacheKeys.Count:###,###,##0} - Data-keys: {dataCacheKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count():###,###,##0} - Html-keys: {htmlCacheKeys.Distinct(StringComparer.OrdinalIgnoreCase).Count():###,###,##0}", "Caches")
					: Task.CompletedTask
			).ConfigureAwait(false);
			await category.RefreshAsync(false, cancellationToken, false, false, doRefresh, writeLogs, correlationID).ConfigureAwait(false);
		}

		static async Task<(List<Category> Objects, long TotalRecords, JToken Thumbnails)> SearchAsync(this RequestInfo requestInfo, string query, IFilterBy<Category> filter, SortBy<Category> sort, int pageSize, int pageNumber, string contentTypeID = null, long totalRecords = -1, bool processCache = true, CancellationToken cancellationToken = default, bool searchThumbnails = false)
		{
			// cache keys
			var cacheKeyOfObjects = string.IsNullOrWhiteSpace(query) ? Extensions.GetCacheKey(filter, sort, pageSize, pageNumber) : null;
			var cacheKeyOfTotalObjects = string.IsNullOrWhiteSpace(query) ? Extensions.GetCacheKeyOfTotalObjects(filter, sort) : null;
			var cacheKeys = string.IsNullOrWhiteSpace(query) ? [cacheKeyOfObjects, cacheKeyOfTotalObjects] : new List<string>();

			// count
			totalRecords = totalRecords > -1
				? totalRecords
				: string.IsNullOrWhiteSpace(query)
					? await Category.CountAsync(filter, contentTypeID, processCache, cacheKeyOfTotalObjects, cancellationToken).ConfigureAwait(false)
					: await Category.CountAsync(query, filter, contentTypeID, cancellationToken).ConfigureAwait(false);

			// search objects
			var objects = totalRecords > 0
				? string.IsNullOrWhiteSpace(query)
					? await Category.FindAsync(filter, sort, pageSize, pageNumber, contentTypeID, processCache, cacheKeyOfObjects, cancellationToken).ConfigureAwait(false)
					: await Category.SearchAsync(query, filter, null, pageSize, pageNumber, contentTypeID, cancellationToken).ConfigureAwait(false)
				: [];

			// update collection
			objects.ForEach(category => category?.Set());

			// search thumbnails
			JToken thumbnails = null;
			if (objects.Count > 0 && searchThumbnails)
				try
				{
					if (requestInfo.IsRefreshRequested())
						objects.ForEach(@object => @object.SendClearFilesCacheRequest(requestInfo.CorrelationID));

					requestInfo.Header["x-thumbnails-as-attachments"] = "true";
					if (!processCache)
					{
						requestInfo.Header["x-no-cache"] = "1";
						requestInfo.Header["x-force-cache"] = "1";
					}

					thumbnails = objects.Count == 1
						? await requestInfo.GetThumbnailsAsync(objects[0].ID, objects[0].Title.Url64Encode(), Utility.ValidationKey, cancellationToken).ConfigureAwait(false)
						: await requestInfo.GetThumbnailsAsync(objects.Select(@object => @object.ID).Join(","), objects.ToJObject("ID", @object => new JValue(@object.Title.Url64Encode())).ToString(Formatting.None), Utility.ValidationKey, cancellationToken).ConfigureAwait(false);
				}
				catch (Exception ex)
				{
					await requestInfo.WriteErrorAsync(ex, "Error occurred while searching attachments", "Files").ConfigureAwait(false);
				}

			// page size to clear related cached
			if (string.IsNullOrWhiteSpace(query))
				cacheKeys.Add(Utility.SetCacheOfPageSize(filter, sort, pageSize));

			// store object identities to clear related cached
			var contentType = objects.FirstOrDefault()?.ContentType;
			if (contentType != null)
				Task.WhenAll
				(
					Utility.Cache.AddSetMembersAsync(contentType.ObjectCacheKeys, objects.Select(@object => @object.GetCacheKey()), Utility.CancellationToken),
					cacheKeys.Count > 0
						? Utility.Cache.AddSetMembersAsync(contentType.GetSetCacheKey(), cacheKeys, Utility.CancellationToken)
						: Task.CompletedTask
				).Execute();

			// return the results
			return (objects, totalRecords, thumbnails);
		}

		internal static async Task<JObject> SearchCategoriesAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var request = requestInfo.GetRequestExpando();

			var query = request.Get<string>("FilterBy.Query");

			var filter = request.Get<ExpandoObject>("FilterBy")?.ToFilterBy<Category>() as FilterBys<Category> ?? Filters<Category>.And();
			var sort = string.IsNullOrWhiteSpace(query) ? request.Get<ExpandoObject>("SortBy")?.ToSortBy<Category>() ?? Sorts<Category>.Ascending("OrderIndex").ThenByAscending("Title") : null;

			var expression = await (requestInfo.GetParameter("x-expression") ?? requestInfo.GetParameter("x-expression-id") ?? requestInfo.GetParameter("expression-id") ?? requestInfo.GetParameter("ExpressionID") ?? "").GetExpressionByIDAsync(cancellationToken).ConfigureAwait(false);
			if (expression != null)
			{
				filter = expression.GetFilterBy<Category>() as FilterBys<Category> ?? filter;
				sort = expression.GetSortBy<Category>() ?? sort;
			}

			var pagination = request.Get<ExpandoObject>("Pagination")?.GetPagination() ?? (-1, 0, 20, 1);
			var pageSize = pagination.PageSize;
			var pageNumber = pagination.PageNumber;

			var organizationID = expression?.SystemID ?? filter.GetValue("SystemID") ?? requestInfo.GetParameter("SystemID") ?? requestInfo.GetParameter("OrganizationID") ?? requestInfo.GetParameter("x-system-id");
			var organization = await (organizationID ?? "").GetOrganizationByIDAsync(cancellationToken).ConfigureAwait(false) ?? throw new InformationInvalidException("The organization is invalid");

			var moduleID = expression?.RepositoryID ?? filter.GetValue("RepositoryID") ?? requestInfo.GetParameter("RepositoryID") ?? requestInfo.GetParameter("ModuleID") ?? requestInfo.GetParameter("x-module-id");
			var module = await (moduleID ?? "").GetModuleByIDAsync(cancellationToken).ConfigureAwait(false);
			if ((module == null && string.IsNullOrWhiteSpace(query)) || (module != null && !organization.ID.IsEquals(module.SystemID)))
				throw new InformationInvalidException("The module is invalid");

			var contentTypeID = expression?.RepositoryEntityID ?? filter.GetValue("RepositoryEntityID") ?? requestInfo.GetParameter("RepositoryEntityID") ?? requestInfo.GetParameter("ContentTypeID") ?? requestInfo.GetParameter("x-content-type-id");
			var contentType = await (contentTypeID ?? "").GetContentTypeByIDAsync(cancellationToken).ConfigureAwait(false);
			if ((contentType == null && string.IsNullOrWhiteSpace(query) && expression?.ContentTypeDefinition == null) || (contentType != null && (!organization.ID.IsEquals(contentType.SystemID) || (module != null && !module.ID.IsEquals(contentType.RepositoryID)))))
				throw new InformationInvalidException("The content-type is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsViewer(module.WorkingPrivileges, null, organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// normalize filter
			if (filter == null || filter.Children == null || filter.Children.Count < 1)
				filter = Filters<Category>.And(Filters<Category>.Equals("SystemID", organization.ID));

			if (filter.GetChild("SystemID") is not FilterBy<Category> filterBySystem)
				filter.Add(Filters<Category>.Equals("SystemID", organization.ID));
			else if (filterBySystem.Value == null)
				filterBySystem.Value = organization.ID;

			if (module != null)
			{
				if (filter.GetChild("RepositoryID") is not FilterBy<Category> filterByRepository)
					filter.Add(Filters<Category>.Equals("RepositoryID", module.ID));
				else if (filterByRepository.Value == null)
					filterByRepository.Value = module.ID;
			}

			if (contentType != null)
			{
				if (filter.GetChild("RepositoryEntityID") is not FilterBy<Category> filterByRepositoryEntity)
					filter.Add(Filters<Category>.Equals("RepositoryEntityID", contentType.ID));
				else if (filterByRepositoryEntity.Value == null)
					filterByRepositoryEntity.Value = contentType.ID;
			}

			if (!string.IsNullOrWhiteSpace(query))
			{
				if (filter.GetChild("ParentID") is FilterBy<Category> filterByParent)
					filter.Children.Remove(filterByParent);
			}
			else if (filter.GetChild("ParentID") is not FilterBy<Category> filterByParent || filterByParent == null)
				filter.Add(Filters<Category>.IsNull("ParentID"));

			filter.Prepare(requestInfo);

			// other parameters
			var showThumbnails = requestInfo.GetParameter("x-object-thumbnails") != null || requestInfo.GetParameter("ShowThumbnails") != null;
			var showURLs = requestInfo.GetParameter("x-object-urls") != null || requestInfo.GetParameter("ShowURLs") != null;
			var showChildren = requestInfo.GetParameter("x-object-children") != null || requestInfo.GetParameter("ShowChildren") != null;
			var addChildren = "true".IsEquals(requestInfo.GetHeaderParameter("x-children"));

			// process cache
			var suffix = string.IsNullOrWhiteSpace(query) ? (showThumbnails ? ":t" : "") + (showURLs ? ":u" : "") + (showChildren ? ":c" : "") : null;
			var cacheKeyOfObjectsJson = string.IsNullOrWhiteSpace(query)
				? Extensions.GetCacheKeyOfObjectsJson(filter, sort, pageSize, pageNumber, string.IsNullOrWhiteSpace(suffix) ? null : suffix)
				: null;

			if (cacheKeyOfObjectsJson != null && !addChildren)
			{
				var json = requestInfo.IsCacheAvailable() ? await Utility.Cache.GetAsync<string>(cacheKeyOfObjectsJson, cancellationToken).ConfigureAwait(false) : null;
				if (!string.IsNullOrWhiteSpace(json))
					return JObject.Parse(json);
			}

			// search if has no cache
			var (objects, totalRecords, thumbnails) = await requestInfo.SearchAsync(query, filter, sort, pageSize, pageNumber, contentType?.ID, pagination.TotalRecords > -1 ? pagination.TotalRecords : -1, requestInfo.IsCacheAvailable(), cancellationToken, showThumbnails).ConfigureAwait(false);

			// build response
			var totalPages = (totalRecords, pageSize).GetTotalPages();
			if (totalPages > 0 && pageNumber > totalPages)
				pageNumber = totalPages;

			if (addChildren || showChildren)
				await objects.Where(category => category != null && category._childrenIDs == null).ForEachAsync(category => category.FindChildrenAsync(cancellationToken), true, false).ConfigureAwait(false);

			var objectsJson = objects.Where(category => category != null).Select(category => category.ToJson(addChildren, false)).ToList();
			var siteURL = organization.DefaultSite?.GetURL(requestInfo.GetHeaderParameter("x-srp-host"), requestInfo.GetParameter("x-url")) + "/";

			if (showThumbnails || showURLs || (showChildren && !addChildren))
				await objectsJson.ForEachAsync(async json =>
				{
					json.Remove("Privileges");
					json.Remove("OriginalPrivileges");
					json.Remove("Notifications");
					json.Remove("EmailSettings");

					var category = await json.Get<string>("ID").GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false);

					if (showThumbnails)
						json["ThumbnailURL"] = organization.NormalizeURLs(thumbnails?.GetThumbnailURL(category.ID), true);

					if (showURLs)
						json["URL"] = organization.NormalizeURLs(category.GetURL(), true, siteURL);

					if (showChildren && !addChildren)
					{
						var childrenJson = category.Children?.Where(cat => cat != null).OrderBy(cat => cat.OrderIndex).Select(cat => cat.ToJson(false, false)).ToList();
						await childrenJson.ForEachAsync(async cjson =>
						{
							cjson.Remove("Privileges");
							cjson.Remove("OriginalPrivileges");
							cjson.Remove("Notifications");
							cjson.Remove("EmailSettings");

							var cat = await cjson.Get<string>("ID").GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false);

							if (showThumbnails)
								await cjson.GenerateThumbnailURLAsync(cat, requestInfo, cancellationToken).ConfigureAwait(false);

							if (showURLs)
								cjson["URL"] = organization.NormalizeURLs(cat.GetURL(), true, siteURL);
						}).ConfigureAwait(false);

						json["Children"] = childrenJson.ToJArray();
					}
				}).ConfigureAwait(false);

			// response
			var response = new JObject
			{
				{ "FilterBy", filter.ToClientJson(query) },
				{ "SortBy", sort?.ToClientJson() },
				{ "Pagination", (totalRecords, totalPages, pageSize, pageNumber).GetPagination() },
				{ "Objects", objectsJson.ToJArray() }
			};

			if (string.IsNullOrWhiteSpace(query) && !addChildren)
				Task.WhenAll
				(
					Utility.Cache.SetAsync(cacheKeyOfObjectsJson, response.ToString(Formatting.None), Utility.CancellationToken),
					Utility.Cache.AddSetMemberAsync(contentType.GetSetCacheKey(), cacheKeyOfObjectsJson, Utility.CancellationToken),
					Utility.IsCacheLogEnabled
						? Utility.WriteLogAsync(requestInfo, $"Update cache when search CMS.Category\r\n- Cache key of JSON: {cacheKeyOfObjectsJson}\r\n- Cache key of Content-Type's set: {contentType.GetSetCacheKey()}", "Caches")
						: Task.CompletedTask
				).Execute();

			return response;
		}

		internal static async Task<JObject> CreateCategoryAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var request = requestInfo.GetBodyExpando();

			var organizationID = request.Get<string>("SystemID") ?? requestInfo.GetParameter("SystemID") ?? requestInfo.GetParameter("x-system-id") ?? requestInfo.GetParameter("OrganizationID");
			var organization = await (organizationID ?? "").GetOrganizationByIDAsync(cancellationToken).ConfigureAwait(false);
			if (organization == null)
				throw new InformationInvalidException("The organization is invalid");

			var moduleID = request.Get<string>("RepositoryID") ?? requestInfo.GetParameter("RepositoryID") ?? requestInfo.GetParameter("x-module-id") ?? requestInfo.GetParameter("ModuleID");
			var module = await (moduleID ?? "").GetModuleByIDAsync(cancellationToken).ConfigureAwait(false);
			if (module == null || !module.SystemID.IsEquals(organization.ID))
				throw new InformationInvalidException("The module is invalid");

			var contentTypeID = request.Get<string>("RepositoryEntityID") ?? requestInfo.GetParameter("RepositoryEntityID") ?? requestInfo.GetParameter("x-content-type-id") ?? requestInfo.GetParameter("ContentTypeID");
			var contentType = await (contentTypeID ?? "").GetContentTypeByIDAsync(cancellationToken).ConfigureAwait(false);
			if (contentType == null || !contentType.SystemID.IsEquals(organization.ID) || !contentType.RepositoryID.IsEquals(module.ID))
				throw new InformationInvalidException("The content-type is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsModerator(module.WorkingPrivileges, null, organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// check the exising the the alias
			var alias = request.Get<string>("Alias");
			if (!string.IsNullOrWhiteSpace(alias) && CategoryProcessor.ExcludedAliases.Contains(alias.NormalizeAlias()))
				throw new AliasIsExistedException($"The alias ({alias.NormalizeAlias()}) is used by another category");

			if (!string.IsNullOrWhiteSpace(alias))
			{
				var existing = await contentType.ID.GetCategoryByAliasAsync(alias.NormalizeAlias(), cancellationToken).ConfigureAwait(false);
				if (existing != null)
					throw new AliasIsExistedException($"The alias ({alias.NormalizeAlias()}) is used by another category");
			}

			// gathering information
			var category = request.CreateCategory("SystemID,RepositoryID,RepositoryEntityID,Privileges,OrderIndex,Created,CreatedID,LastModified,LastModifiedID", obj =>
			{
				obj._childrenIDs = new List<string>();
				obj.ID = string.IsNullOrWhiteSpace(obj.ID) || !obj.ID.IsValidUUID() ? UtilityService.NewUUID : obj.ID;
				obj.SystemID = organization.ID;
				obj.RepositoryID = module.ID;
				obj.RepositoryEntityID = contentType.ID;
				obj.ParentID = obj.ParentCategory != null ? obj.ParentID : null;
				obj.Created = obj.LastModified = DateTime.Now;
				obj.CreatedID = obj.LastModifiedID = requestInfo.Session.User.ID;
			});
			category.Notifications?.WebHooks?.Validate(requestInfo, category.Organization, category.Module, category.ContentType, category);

			// prepare order index
			category.OrderIndex = (await CategoryProcessor.GetLastOrderIndexAsync(category.SystemID, category.RepositoryID, category.RepositoryEntityID, category.ParentID, cancellationToken).ConfigureAwait(false)) + 1;

			// create new
			await Category.CreateAsync(category, cancellationToken).ConfigureAwait(false);
			Utility.NotRecognizedAliases.Remove(category.Set().ContentType.ID.GetCategoryAliasKey(category.Alias));

			// send messages
			var objectName = category.GetObjectName();
			var response = category.ToJson(true, false);

			new UpdateMessage
			{
				Type = $"{requestInfo.ServiceName}#{objectName}#Create",
				DeviceID = "*",
				Data = response
			}.Send();

			new CommunicateMessage(requestInfo.ServiceName)
			{
				Type = $"{objectName}#Create",
				Data = response,
				ExcludedNodeID = Utility.NodeID
			}.Send();

			var parentCategory = category.ParentCategory;
			if (parentCategory != null)
			{
				parentCategory.ClearRelatedCacheAsync(Utility.CancellationToken, requestInfo.CorrelationID, true, true, false, requestInfo.IsWriteCacheLogs()).Execute();
				parentCategory = await parentCategory.RefreshAsync(false, cancellationToken, true, false, false, requestInfo.IsWriteCacheLogs(), requestInfo.CorrelationID).ConfigureAwait(false);
				if (parentCategory._childrenIDs.IndexOf(category.ID) < 0)
				{
					parentCategory._childrenIDs.Add(category.ID);
					parentCategory.Set(false, true);
				}

				var json = parentCategory.ToJson(true, false);
				new UpdateMessage
				{
					Type = $"{requestInfo.ServiceName}#{objectName}#Update",
					Data = json,
					DeviceID = "*"
				}.Send();
				new CommunicateMessage(requestInfo.ServiceName)
				{
					Type = $"{objectName}#Update",
					Data = json,
					ExcludedNodeID = Utility.NodeID
				}.Send();
			}

			// response
			Task.WhenAll
			(
				category.ClearRelatedCacheAsync(Utility.CancellationToken, requestInfo.CorrelationID, true, true, category.Status.Equals(ApprovalStatus.Published), requestInfo.IsWriteCacheLogs()),
				category.SendNotificationAsync("Create", category.ContentType.Notifications, ApprovalStatus.Draft, category.Status, requestInfo, Utility.CancellationToken),
				category.Organization.GetSchedulingTasksAsync(Utility.CancellationToken),
				Utility.Cache.AddSetMemberAsync(category.ContentType.ObjectCacheKeys, category.GetCacheKey(), Utility.CancellationToken)
			).Execute();

			return response;
		}

		internal static async Task<JObject> GetCategoryAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var identity = requestInfo.GetObjectIdentity(true, true) ?? "";
			var contentTypeID = requestInfo.GetParameter("RepositoryEntityID") ?? requestInfo.GetParameter("x-content-type-id") ?? requestInfo.GetParameter("ContentTypeID") ?? "";

			var category = await (identity.IsValidUUID() ? identity.GetCategoryByIDAsync(cancellationToken) : contentTypeID.GetCategoryByAliasAsync(identity, cancellationToken)).ConfigureAwait(false) ?? throw new InformationNotFoundException();
			if (category.Organization == null || category.Module == null)
				throw new InformationInvalidException("The organization/module is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsViewer(category.Module.WorkingPrivileges, null, category.Organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// special actions: clear cache / refresh
			var writeLogs = requestInfo.IsWriteCacheLogs();
			var isClearCache = requestInfo.IsAuthenticated() && "cache".IsEquals(requestInfo.GetObjectIdentity()) && requestInfo.ContainsKey("x-clear-cache");
			var isRefresh = requestInfo.IsRefreshRequested() || (requestInfo.IsAuthenticated() && ("refresh".IsEquals(requestInfo.GetObjectIdentity()) || category._childrenIDs == null));

			if (isClearCache)
				await category.ClearRelatedCacheAsync(cancellationToken, requestInfo.CorrelationID, true, true, isRefresh, writeLogs);

			if (isRefresh)
			{
				if (requestInfo.ContainsKey("x-clear-cache"))
					await category.ClearRelatedCacheAsync(cancellationToken, requestInfo.CorrelationID, true, false, false, writeLogs);

				category = await category.RefreshAsync(true, cancellationToken, true, true, !isClearCache, writeLogs, requestInfo.CorrelationID).ConfigureAwait(false);
				category.SendClearFilesCacheRequest(requestInfo.CorrelationID);
				Utility.NotRecognizedAliases.Remove(category.ContentType.ID.GetCategoryAliasKey(category.Alias));

				var privileges = category.WorkingPrivileges;
				var parentPrivileges = category.ParentCategory?.WorkingPrivileges;
				var isAdministrator = requestInfo.Session.User.IsAdministrator(privileges, parentPrivileges, category.Organization, false);
				var isModerator = requestInfo.Session.User.IsModerator(privileges, parentPrivileges, category.Organization, false);
				var isEditor = requestInfo.Session.User.IsEditor(privileges, parentPrivileges, category.Organization, false);
				var isContributor = requestInfo.Session.User.IsContributor(privileges, parentPrivileges, category.Organization, false);
				var isViewer = requestInfo.Session.User.IsViewer(privileges, parentPrivileges, category.Organization, false);
				await requestInfo.WriteLogAsync($"Refresh an individual CMS.Category [{category.Title}]" + "\r\n\r\n"
					+ $"- Working privileges: System Administrator => {isSystemAdministrator} - Administrator => {isAdministrator} - Moderator => {isModerator} - Editor => {isEditor} - Contributor => {isContributor} - Viewer => {isViewer}" + "\r\n\r\n"
					+ $"- Category: {category.ToJson(false, false)}" + "\r\n\r\n"
					+ $"- Content-Type: {category.ContentType?.ToJson()}" + "\r\n\r\n"
					+ $"- Module: {category.Module?.ToJson(false, false)}" + "\r\n\r\n"
					+ $"- Organization: {category.Organization?.ToJson(false, false)}"
				, "Refreshs").ConfigureAwait(false);
			}
			else if (category._childrenIDs == null)
				category = await category.RefreshAsync(false, cancellationToken, true, true, false, writeLogs, requestInfo.CorrelationID).ConfigureAwait(false);

			// response
			Utility.Cache.AddSetMemberAsync(category.ContentType.ObjectCacheKeys, category.GetCacheKey(), Utility.CancellationToken).Execute();
			var response = category.ToJson(true, false).UpdateVersions(await category.FindVersionsAsync(requestInfo.IsCacheAvailable(), cancellationToken, false).ConfigureAwait(false));
			var objectName = category.GetObjectName();

			if (isRefresh)
				new CommunicateMessage(requestInfo.ServiceName)
				{
					Type = $"{objectName}#Update",
					Data = response,
					ExcludedNodeID = Utility.NodeID
				}.Send();

			new UpdateMessage
			{
				Type = $"{requestInfo.ServiceName}#{objectName}#Update",
				Data = response,
				DeviceID = "*",
				ExcludedDeviceID = isRefresh ? "" : requestInfo.Session.DeviceID
			}.Send();

			return response;
		}

		static async Task UpdateRelatedOnUpdatedAsync(this Category category, RequestInfo requestInfo, string oldParentID, CancellationToken cancellationToken)
		{
			// update parent
			var objectName = category.GetObjectName();
			var parentCategory = category.ParentCategory;
			if (parentCategory != null && !category.ParentID.IsEquals(oldParentID))
			{
				parentCategory.ClearRelatedCacheAsync(Utility.CancellationToken, requestInfo.CorrelationID, true, true, false, requestInfo.IsWriteCacheLogs()).Execute();
				parentCategory = await parentCategory.RefreshAsync(false, cancellationToken, true, false, false, requestInfo.IsWriteCacheLogs(), requestInfo.CorrelationID).ConfigureAwait(false);
				if (parentCategory._childrenIDs.IndexOf(category.ID) < 0)
				{
					parentCategory._childrenIDs.Add(category.ID);
					parentCategory.Set(false, true);
				}

				var json = parentCategory.ToJson(true, false);
				var versions = await parentCategory.FindVersionsAsync(requestInfo.IsCacheAvailable(), cancellationToken, false).ConfigureAwait(false);
				new UpdateMessage
				{
					Type = $"{requestInfo.ServiceName}#{objectName}#Update",
					Data = json.UpdateVersions(versions),
					DeviceID = "*"
				}.Send();
				new CommunicateMessage(requestInfo.ServiceName)
				{
					Type = $"{objectName}#Update",
					Data = json,
					ExcludedNodeID = Utility.NodeID
				}.Send();
			}

			// update old parent
			if (!string.IsNullOrWhiteSpace(oldParentID) && !oldParentID.IsEquals(category.ParentID))
			{
				parentCategory = await oldParentID.GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false);
				if (parentCategory != null)
				{
					parentCategory.ClearRelatedCacheAsync(Utility.CancellationToken, requestInfo.CorrelationID, true, true, false, requestInfo.IsWriteCacheLogs()).Execute();
					parentCategory = await parentCategory.RefreshAsync(false, cancellationToken, true, false, false, requestInfo.IsWriteCacheLogs(), requestInfo.CorrelationID).ConfigureAwait(false);
					parentCategory._childrenIDs.Remove(category.ID);
					parentCategory._children = null;

					var versions = await parentCategory.FindVersionsAsync(requestInfo.IsCacheAvailable(), cancellationToken, false).ConfigureAwait(false);
					var json = parentCategory.Set(false, true).ToJson(true, false);
					new UpdateMessage
					{
						Type = $"{requestInfo.ServiceName}#{objectName}#Update",
						Data = json.UpdateVersions(versions),
						DeviceID = "*"
					}.Send();
					new CommunicateMessage(requestInfo.ServiceName)
					{
						Type = $"{objectName}#Update",
						Data = json,
						ExcludedNodeID = Utility.NodeID
					}.Send();
				}
			}
		}

		internal static async Task<JObject> UpdateCategoryAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var category = await (requestInfo.GetObjectIdentity() ?? "").GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false) ?? throw new InformationNotFoundException();
			if (category.Organization == null || category.Module == null)
				throw new InformationInvalidException("The organization/module is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsModerator(category.Module.WorkingPrivileges, null, category.Organization);
			if (!gotRights)
				throw new AccessDeniedException();

			var oldParentID = category.ParentID;
			var oldAlias = category.Alias;
			var oldStatus = category.Status;

			var request = requestInfo.GetBodyExpando();
			var alias = request.Get<string>("Alias");
			if (!string.IsNullOrWhiteSpace(alias) && CategoryProcessor.ExcludedAliases.Contains(alias.NormalizeAlias()))
				throw new AliasIsExistedException($"The alias ({alias.NormalizeAlias()}) is used by another category");

			if (!string.IsNullOrWhiteSpace(alias) && !alias.IsEquals(oldAlias))
			{
				var existing = await category.RepositoryEntityID.GetCategoryByAliasAsync(alias.NormalizeAlias(), cancellationToken).ConfigureAwait(false);
				if (existing != null && !existing.ID.IsEquals(category.ID))
					throw new InformationExistedException($"The alias ({category.Alias}) was used by another category");
			}

			category.Update(request, "ID,SystemID,RepositoryID,RepositoryEntityID,Privileges,ParentID,OrderIndex,Created,CreatedID,LastModified,LastModifiedID", _ =>
			{
				category.Alias = string.IsNullOrWhiteSpace(category.Alias) ? oldAlias : category.Alias.NormalizeAlias();
				category.ParentID = request.Get<string>("ParentID");
				category.LastModified = DateTime.Now;
				category.LastModifiedID = requestInfo.Session.User.ID;
			});
			category.Notifications?.WebHooks?.Validate(requestInfo, category.Organization, category.Module, category.ContentType, category);

			var parentCategory = await (category.ParentID ?? "").GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false);
			if ((parentCategory != null && !parentCategory.ID.IsEquals(oldParentID)) || (oldParentID != null && !oldParentID.IsEquals(category.ParentID)))
				category.OrderIndex = 1 + await CategoryProcessor.GetLastOrderIndexAsync(category.SystemID, category.RepositoryID, category.RepositoryEntityID, category.ParentID, cancellationToken).ConfigureAwait(false);

			// update
			await Category.UpdateAsync(category, requestInfo.Session.User.ID, Utility.IsCacheAvailable(), cancellationToken).ConfigureAwait(false);
			Utility.NotRecognizedAliases.Remove(category.Set(false, false, oldAlias).ContentType.ID.GetCategoryAliasKey(category.Alias));

			var writeLogs = requestInfo.IsWriteCacheLogs();
			if (writeLogs)
			{
				var current = await Category.GetAsync(category.ID, cancellationToken, false).ConfigureAwait(false);
				await requestInfo.WriteLogAsync($"Update successful [{category.Title} - ID: {category.ID} - ParentID: {current?.ParentID}]", "Caches").ConfigureAwait(false);
			}

			// update cache & send notification
			if (parentCategory != null && !parentCategory.ID.IsEquals(oldParentID))
				await parentCategory.ClearRelatedCacheAsync(cancellationToken, requestInfo.CorrelationID, true, false, false, writeLogs).ConfigureAwait(false);

			Task.WhenAll
			(
				category.ClearRelatedCacheAsync(Utility.CancellationToken, requestInfo.CorrelationID, true, true, true, writeLogs),
				category.UpdateRelatedOnUpdatedAsync(requestInfo, oldParentID, Utility.CancellationToken),
				category.SendNotificationAsync("Update", category.ContentType.Notifications, oldStatus, category.Status, requestInfo, Utility.CancellationToken),
				category.Organization.GetSchedulingTasksAsync(Utility.CancellationToken),
				Utility.Cache.AddSetMemberAsync(category.ContentType.ObjectCacheKeys, category.GetCacheKey(), Utility.CancellationToken)
			).Execute(ex => Utility.WriteErrorAsync(ex, $"Error occurred while working with cache/task when update [{category.Title}] => {ex.Message}", "Caches", requestInfo.CorrelationID));

			// send update messages
			var response = category.ToJson(true, false).UpdateVersions(await category.FindVersionsAsync(requestInfo.IsCacheAvailable(), cancellationToken, false).ConfigureAwait(false));
			var objectName = category.GetObjectName();
			var oldParentCategory = !string.IsNullOrWhiteSpace(oldParentID) && !oldParentID.IsEquals(category.ParentID)
				? await oldParentID.GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false)
				: null;

			if (oldParentCategory != null)
			{
				oldParentCategory = await oldParentCategory.RefreshAsync(false, cancellationToken, true, false, false, writeLogs, requestInfo.CorrelationID).ConfigureAwait(false);
				response["OldParentID"] = oldParentCategory.ID;
				new CommunicateMessage(requestInfo.ServiceName)
				{
					Type = $"{objectName}#Update",
					Data = oldParentCategory.Set(false, true).ToJson(true, false),
					ExcludedNodeID = Utility.NodeID
				}.Send();
			}

			new CommunicateMessage(requestInfo.ServiceName)
			{
				Type = $"{objectName}#Update",
				Data = response,
				ExcludedNodeID = Utility.NodeID
			}.Send();

			new UpdateMessage
			{
				Type = $"{requestInfo.ServiceName}#{objectName}#Update",
				Data = response,
				DeviceID = "*"
			}.Send();

			return response;
		}

		internal static async Task<JObject> UpdateCategoriesAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var request = requestInfo.GetBodyJson();

			var category = await (request.Get<string>("CategoryID") ?? requestInfo.GetParameter("CategoryID") ?? requestInfo.GetParameter("x-category-id") ?? "").GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false);
			var organization = category != null
				? category.Organization
				: await (request.Get<string>("SystemID") ?? requestInfo.GetParameter("SystemID") ?? requestInfo.GetParameter("x-system-id") ?? "").GetOrganizationByIDAsync(cancellationToken).ConfigureAwait(false);
			if (organization == null)
				throw new InformationInvalidException("The organization is invalid");
			var module = category != null
				? category.Module
				: await (request.Get<string>("RepositoryID") ?? requestInfo.GetParameter("RepositoryID") ?? requestInfo.GetParameter("x-module-id") ?? "").GetModuleByIDAsync(cancellationToken).ConfigureAwait(false);
			if (module == null || !module.SystemID.IsEquals(organization.ID))
				throw new InformationInvalidException("The module is invalid");
			var contentType = category != null
				? category.ContentType
				: await (request.Get<string>("RepositoryEntityID") ?? requestInfo.GetParameter("RepositoryEntityID") ?? requestInfo.GetParameter("x-content-type-id") ?? "").GetContentTypeByIDAsync(cancellationToken).ConfigureAwait(false);
			if (contentType == null || !contentType.SystemID.IsEquals(organization.ID) || !contentType.RepositoryID.IsEquals(module.ID))
				throw new InformationInvalidException("The content-type is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsModerator(module.WorkingPrivileges, null, organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// update
			var objectName = category != null
				? category.GetObjectName()
				: typeof(Category).GetTypeName(true);

			var items = category != null
				? category.Children
				: await organization.ID.FindCategoriesAsync(module.ID, contentType.ID, null, requestInfo.IsCacheAvailable(), cancellationToken, false).ConfigureAwait(false);

			Category first = null;
			await request.Get<JArray>("Categories").ForEachAsync(async info =>
			{
				var id = info.Get<string>("ID");
				var orderIndex = info.Get<int>("OrderIndex");
				var item = items.Find(i => i.ID.IsEquals(id));
				if (item != null)
				{
					item.OrderIndex = orderIndex;
					item.LastModified = DateTime.Now;
					item.LastModifiedID = requestInfo.Session.User.ID;

					await Category.UpdateAsync(item, requestInfo.Session.User.ID, requestInfo.IsCacheAvailable(), cancellationToken).ConfigureAwait(false);
					item.Set().SendNotification("Update", item.ContentType.Notifications, item.Status, item.Status, requestInfo);

					var json = item.ToJson(true, false);
					var versions = await item.FindVersionsAsync(requestInfo.IsCacheAvailable(), cancellationToken, false).ConfigureAwait(false);
					new UpdateMessage
					{
						Type = $"{requestInfo.ServiceName}#{objectName}#Update",
						Data = json.UpdateVersions(versions),
						DeviceID = "*"
					}.Send();
					new CommunicateMessage(requestInfo.ServiceName)
					{
						Type = $"{objectName}#Update",
						Data = json,
						ExcludedNodeID = Utility.NodeID
					}.Send();

					first = first ?? item;
				}
			});

			if (category != null)
			{
				await category.ClearRelatedCacheAsync(cancellationToken, requestInfo.CorrelationID, true, true, false, requestInfo.IsWriteCacheLogs()).ConfigureAwait(false);
				category = await category.RefreshAsync(false, cancellationToken, true, false, true, requestInfo.IsWriteCacheLogs(), requestInfo.CorrelationID).ConfigureAwait(false);

				var json = category.ToJson(true, false);
				var versions = await category.FindVersionsAsync(requestInfo.IsCacheAvailable(), cancellationToken, false).ConfigureAwait(false);
				new UpdateMessage
				{
					Type = $"{requestInfo.ServiceName}#{objectName}#Update",
					Data = json.UpdateVersions(versions),
					DeviceID = "*"
				}.Send();
				new CommunicateMessage(requestInfo.ServiceName)
				{
					Type = $"{objectName}#Update",
					Data = json,
					ExcludedNodeID = Utility.NodeID
				}.Send();
			}
			else if (first != null)
				first.ClearRelatedCacheAsync(Utility.CancellationToken, requestInfo.CorrelationID, true, true, true, requestInfo.IsWriteCacheLogs()).Execute();

			category.Organization.GetSchedulingTasksAsync(Utility.CancellationToken).Execute();
			return new JObject();
		}

		internal static async Task<JObject> DeleteCategoryAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var category = await (requestInfo.GetObjectIdentity() ?? "").GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false) ?? throw new InformationNotFoundException();
			if (category.Organization == null || category.Module == null)
				throw new InformationInvalidException("The organization/module is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsModerator(category.Module.WorkingPrivileges, null, category.Organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// update to root
			var updateChildren = requestInfo.Header.TryGetValue("x-children", out var childrenMode) && "set-null".IsEquals(childrenMode);
			if (updateChildren)
			{
				var objectName = category.GetObjectName();
				var children = await category.FindChildrenAsync(cancellationToken, false).ConfigureAwait(false);
				await children.ForEachAsync(async child =>
				{
					child.ParentID = null;
					child.LastModified = DateTime.Now;
					child.LastModifiedID = requestInfo.Session.User.ID;

					await Category.UpdateAsync(child, requestInfo.Session.User.ID, requestInfo.IsCacheAvailable(), cancellationToken).ConfigureAwait(false);
					await child.SendNotificationAsync("Update", child.ContentType.Notifications, child.Status, child.Status, requestInfo, cancellationToken).ConfigureAwait(false);

					var json = child.Set().ToJson(true, false);
					var versions = await child.FindVersionsAsync(requestInfo.IsCacheAvailable(), cancellationToken, false).ConfigureAwait(false);
					new UpdateMessage
					{
						Type = $"{requestInfo.ServiceName}#{objectName}#Update",
						Data = json.UpdateVersions(versions),
						DeviceID = "*"
					}.Send();
					new CommunicateMessage(requestInfo.ServiceName)
					{
						Type = $"{objectName}#Update",
						Data = json,
						ExcludedNodeID = Utility.NodeID
					}.Send();
				}, true, false).ConfigureAwait(false);
			}

			// delete
			return await category.DeleteAsync(requestInfo, !updateChildren, true, true, cancellationToken).ConfigureAwait(false);
		}

		internal static async Task<JObject> DeleteAsync(this Category category, RequestInfo requestInfo, bool deleteChildren, bool updateCache, bool sendUpdatingMessages, CancellationToken cancellationToken)
		{
			if (deleteChildren)
			{
				var children = await category.FindChildrenAsync(cancellationToken, false).ConfigureAwait(false) ?? [];
				await children.ForEachAsync(child => child.DeleteAsync(requestInfo, deleteChildren, updateCache, sendUpdatingMessages, cancellationToken), true, false).ConfigureAwait(false);
			}

			await requestInfo.DeleteFilesAsync(category.SystemID, category.RepositoryEntityID, category.ID, Utility.ValidationKey, cancellationToken).ConfigureAwait(false);
			await Category.DeleteAsync(category.ID, requestInfo.Session.User.ID, cancellationToken).ConfigureAwait(false);
			category.Remove();

			if (updateCache)
				Task.WhenAll
				(
					category.Organization.GetSchedulingTasksAsync(Utility.CancellationToken),
					category.ClearRelatedCacheAsync(Utility.CancellationToken, requestInfo.CorrelationID, true, true, true, requestInfo.IsWriteCacheLogs()),
					Utility.Cache.RemoveSetMemberAsync(category.ContentType.ObjectCacheKeys, category.GetCacheKey(), Utility.CancellationToken)
				).Execute();

			var json = sendUpdatingMessages ? category.ToJson() : null;
			if (sendUpdatingMessages)
			{
				var objectName = category.GetObjectName();
				new UpdateMessage
				{
					Type = $"{requestInfo.ServiceName}#{objectName}#Delete",
					Data = json,
					DeviceID = "*"
				}.Send();
				new CommunicateMessage(requestInfo.ServiceName)
				{
					Type = $"{objectName}#Delete",
					Data = json,
					ExcludedNodeID = Utility.NodeID
				}.Send();
			}

			await category.SendNotificationAsync("Delete", category.ContentType?.Notifications, category.Status, category.Status, requestInfo, cancellationToken).ConfigureAwait(false);
			return json;
		}

		internal static JArray GenerateBreadcrumbs(this Category category, string desktop = null)
		{
			var breadcrumbs = new List<Tuple<string, string>>
			{
				new Tuple<string, string>(category.Title, category.GetURL(desktop))
			};

			var parentCategory = category.ParentCategory;
			while (parentCategory != null)
			{
				breadcrumbs.Insert(0, new Tuple<string, string>(parentCategory.Title, parentCategory.GetURL(desktop)));
				parentCategory = parentCategory.ParentCategory;
			}

			return breadcrumbs.Select(breadcrumb => new JObject
			{
				{ "Text", breadcrumb.Item1 },
				{ "URL", breadcrumb.Item2 }
			}).ToJArray();
		}

		internal static async Task<JObject> GenerateAsync(RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var requestJson = requestInfo.BodyAsJson;
			var options = requestJson.Get("Options", new JObject()).ToExpandoObject();

			var organizationJson = requestJson.Get("Organization", new JObject());
			var moduleJson = requestJson.Get("Module", new JObject());
			var contentTypeJson = requestJson.Get("ContentType", new JObject());
			var expressionJson = requestJson.Get("Expression", new JObject());
			var desktopsJson = requestJson.Get("Desktops", new JObject());

			var paginationJson = requestJson.Get("Pagination", new JObject());
			var pageSize = paginationJson.Get("PageSize", 7);
			var pageNumber = paginationJson.Get("PageNumber", 1);

			var contentTypeID = contentTypeJson.Get<string>("ID");
			var parentID = requestJson.Get<string>("ParentIdentity");

			var desktop = desktopsJson.Get<string>("Specified");
			desktop = !string.IsNullOrWhiteSpace(desktop) ? desktop : desktopsJson.Get<string>("ContentType");
			desktop = !string.IsNullOrWhiteSpace(desktop) ? desktop : desktopsJson.Get<string>("Module");
			desktop = !string.IsNullOrWhiteSpace(desktop) ? desktop : desktopsJson.Get<string>("IsDefault");

			// check permission
			var contentType = await (contentTypeID ?? "").GetContentTypeByIDAsync(cancellationToken).ConfigureAwait(false);
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsViewer(contentType?.WorkingPrivileges, null, contentType?.Organization);
			if (!gotRights)
			{
				var organization = contentType?.Organization ?? await organizationJson.Get("ID", "").GetOrganizationByIDAsync(cancellationToken).ConfigureAwait(false);
				gotRights = requestInfo.Session.User.IsViewer(contentType?.WorkingPrivileges, null, organization);
			}
			if (!gotRights)
				throw new AccessDeniedException();

			// prepare filtering expression
			if (!(expressionJson.Get<JObject>("FilterBy")?.ToFilter<Category>() is FilterBys<Category> filter) || filter.Children == null || filter.Children.Count < 1)
				filter = Filters<Category>.And
				(
					Filters<Category>.Equals("SystemID", "@request.Body(Organization.ID)"),
					Filters<Category>.Equals("RepositoryID", "@request.Body(Module.ID)"),
					Filters<Category>.Equals("RepositoryEntityID", "@request.Body(ContentType.ID)"),
					string.IsNullOrWhiteSpace(parentID) || !parentID.IsValidUUID() ? Filters<Category>.IsNull("ParentID") : Filters<Category>.Equals("ParentID", parentID)
				);

			if (filter.GetChild("RepositoryEntityID") == null && contentType != null)
				filter.Add(Filters<Category>.Equals("RepositoryEntityID", contentType.ID));

			if (filter.GetChild("ParentID") == null)
				filter.Add(string.IsNullOrWhiteSpace(parentID) || !parentID.IsValidUUID() ? Filters<Category>.IsNull("ParentID") : Filters<Category>.Equals("ParentID", parentID));

			var filterBy = new JObject
			{
				{ "API", filter.ToJson().ToString(Formatting.None) },
			};
			filter.Prepare(requestInfo);
			filterBy["App"] = filter.ToClientJson().ToString(Formatting.None);

			// prepare sorting expression
			var sort = expressionJson.Get<JObject>("SortBy")?.ToSort<Category>() ?? Sorts<Category>.Ascending("OrderIndex").ThenByAscending("Title");
			var sortBy = new JObject
			{
				{ "API", sort.ToJson().ToString(Formatting.None) },
				{ "App", sort.ToClientJson().ToString(Formatting.None) }
			};

			// search
			var showThumbnails = options.Get("ShowThumbnails", options.Get("ShowThumbnail", false)) || options.Get("ShowPngThumbnails", false) || options.Get("ShowAsPngThumbnails", false);
			var pngThumbnails = options.Get("ThumbnailsAsPng", options.Get("ThumbnailAsPng", options.Get("ShowPngThumbnails", options.Get("ShowAsPngThumbnails", false))));
			var thumbnailsWidth = options.Get("ThumbnailsWidth", options.Get("ThumbnailWidth", 0));
			var thumbnailsHeight = options.Get("ThumbnailsHeight", options.Get("ThumbnailHeight", 0));

			var (objects, totalRecords, thumbnails) = await requestInfo.SearchAsync(null, filter, sort, pageSize, pageNumber, contentTypeID, -1, Utility.IsCacheAvailable(), cancellationToken).ConfigureAwait(false);

			// build response
			var level = options.Get("Level", 1);
			var maxLevel = options.Get("MaxLevel", 0);
			var addChildren = options.Get("ShowChildrens", options.Get("ShowChildren", options.Get("AddChildrens", options.Get("AddChildren", false))));

			if (addChildren)
				await objects.Where(category => category._childrenIDs == null).ForEachAsync(category => category.FindChildrenAsync(cancellationToken), true, false).ConfigureAwait(false);

			var categories = objects.Select(category => category.ToJson(
				addChildren,
				false,
				json =>
				{
					json.Remove("Privileges");
					json.Remove("Notifications");
					json.Remove("EmailSettings");
					json["Summary"] = category.Description?.NormalizeHTMLBreaks();
					json["URL"] = category.GetURL(desktop);
					json["ThumbnailURL"] = thumbnails?.GetThumbnailURL(category.ID, thumbnailsWidth, thumbnailsHeight, pngThumbnails);
				},
				async (json, cat) =>
				{
					json.Remove("Privileges");
					json.Remove("Notifications");
					json.Remove("EmailSettings");
					json["Summary"] = cat.Description?.NormalizeHTMLBreaks();
					json["URL"] = cat.GetURL(desktop);
					if (showThumbnails)
						await json.GenerateThumbnailURLAsync(cat, requestInfo, cancellationToken, thumbnailsWidth, thumbnailsHeight, pngThumbnails).ConfigureAwait(false);
				},
				level,
				maxLevel
			)).ToJArray();

			return new JObject
			{
				{ "Data", categories },
				{ "FilterBy", filterBy },
				{ "SortBy", sortBy }
			};
		}

		static async Task GenerateThumbnailURLAsync(this JObject json, Category category, RequestInfo requestInfo, CancellationToken cancellationToken, int thumbnailsWidth = 0, int thumbnailsHeight = 0, bool pngThumbnails = false)
		{
			try
			{
				var thumbs = await requestInfo.GetThumbnailsAsync(category.ID, category.Title.Url64Encode(), Utility.ValidationKey, cancellationToken).ConfigureAwait(false);
				json["ThumbnailURL"] = thumbs?.GetThumbnailURL(category.ID, thumbnailsWidth, thumbnailsHeight, pngThumbnails) ?? "";
			}
			catch (Exception ex)
			{
				await requestInfo.WriteErrorAsync(ex, $"Error occurred while fetching thumbnails of a category => {ex.Message}").ConfigureAwait(false);
			}
		}

		internal static async Task<JObject> GenerateMenuAsync(this RequestInfo requestInfo, Category category, string thumbnailURL, int level, int maxLevel = 0, int thumbnailsWidth = 0, int thumbnailsHeight = 0, bool pngThumbnails = false, CancellationToken cancellationToken = default)
		{
			// generate the menu item
			var url = category.GetURL();
			var menu = new JObject
			{
				{ "ID", category.ID },
				{ "Title", category.Title },
				{ "Description", category.Description?.NormalizeHTMLBreaks() },
				{ "Image", thumbnailURL },
				{ "URL", url },
				{ "Target", null },
				{ "Level", level },
				{ "Selected", false }
			};

			// generate children
			JArray subMenu = null;
			if (maxLevel < 1 || level < maxLevel)
			{
				// get children
				if (category._childrenIDs == null)
				{
					await category.FindChildrenAsync(cancellationToken, false).ConfigureAwait(false);
					category.Set(false, true);
				}

				// generate children
				var children = category.Children;
				if (children.Any())
				{
					var thumbnails = children.Count == 1
						? await requestInfo.GetThumbnailsAsync(children[0].ID, children[0].Title.Url64Encode(), Utility.ValidationKey, cancellationToken).ConfigureAwait(false)
						: await requestInfo.GetThumbnailsAsync(children.Select(child => child.ID).Join(","), children.ToJObject("ID", child => new JValue(child.Title.Url64Encode())).ToString(Formatting.None), Utility.ValidationKey, cancellationToken).ConfigureAwait(false);
					subMenu = new JArray();
					await children.ForEachAsync(async child => subMenu.Add(await requestInfo.GenerateMenuAsync(child, thumbnails?.GetThumbnailURL(child.ID, thumbnailsWidth, thumbnailsHeight, pngThumbnails), level + 1, maxLevel, thumbnailsWidth, thumbnailsHeight, pngThumbnails, cancellationToken).ConfigureAwait(false)), true, false).ConfigureAwait(false);
				}

				// update children
				if (subMenu != null && subMenu.Any())
					menu["SubMenu"] = new JObject
					{
						{ "Menu", subMenu }
					};
			}

			// return the menu item
			return menu;
		}

		internal static async Task<JObject> SyncCategoryAsync(this RequestInfo requestInfo, CancellationToken cancellationToken, bool sendNotifications = false, bool dontCreateNewVersion = false)
		{
			var @event = requestInfo.GetParameter("event") ?? requestInfo.GetParameter("x-original-event");
			if (string.IsNullOrWhiteSpace(@event) || !@event.IsEquals("Delete"))
				@event = "Update";

			var data = requestInfo.GetBodyExpando();
			var category = await data.Get<string>("ID").GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false);
			var oldAlias = category?.Alias;

			if (!@event.IsEquals("Delete"))
			{
				if (category == null)
				{
					category = Category.CreateInstance(data);
					category.Extras = data.Get<string>("Extras") ?? category.Extras;
					await Category.CreateAsync(category, cancellationToken).ConfigureAwait(false);
				}
				else
				{
					category.Fill(data);
					category.Extras = data.Get<string>("Extras") ?? category.Extras;
					await Category.UpdateAsync(category, dontCreateNewVersion, requestInfo.IsCacheAvailable(), cancellationToken).ConfigureAwait(false);
				}
				category.Set();
			}
			else if (category != null)
				await Category.DeleteAsync(category.ID, category.LastModifiedID, cancellationToken).ConfigureAwait(false);

			// stop if has no info
			if (category == null)
				return new JObject();

			// update cache & notifications
			Task.WhenAll
			(
				category.ClearRelatedCacheAsync(Utility.CancellationToken, requestInfo.CorrelationID),
				category.ContentType != null
					? Task.WhenAll
					(
						@event.IsEquals("Delete")
							? Utility.Cache.RemoveSetMemberAsync(category.ContentType.ObjectCacheKeys, category.GetCacheKey(), Utility.CancellationToken)
							: Utility.Cache.AddSetMemberAsync(category.ContentType.ObjectCacheKeys, category.GetCacheKey(), Utility.CancellationToken),
						sendNotifications
							? category.SendNotificationAsync(@event, category.ContentType.Notifications, category.Status, category.Status, requestInfo, Utility.CancellationToken)
							: Task.CompletedTask
					)
					: Task.CompletedTask
			).Execute();

			// send update messages
			var json = @event.IsEquals("Delete")
				? category.Remove().ToJson()
				: category.Set(false, false, oldAlias).ToJson();
			var objectName = category.GetObjectName();
			new UpdateMessage
			{
				Type = $"{requestInfo.ServiceName}#{objectName}#{@event}",
				Data = json,
				DeviceID = "*"
			}.Send();
			new CommunicateMessage(requestInfo.ServiceName)
			{
				Type = $"{objectName}#{@event}",
				Data = json,
				ExcludedNodeID = Utility.NodeID
			}.Send();
			return json;
		}

		internal static async Task<JObject> RollbackCategoryAsync(this RequestInfo requestInfo, bool isSystemAdministrator, CancellationToken cancellationToken)
		{
			// prepare
			var category = await (requestInfo.GetObjectIdentity() ?? "").GetCategoryByIDAsync(cancellationToken).ConfigureAwait(false) ?? throw new InformationNotFoundException();
			if (category.Organization == null || category.Module == null)
				throw new InformationInvalidException("The organization/module is invalid");

			// check permission
			var gotRights = isSystemAdministrator || requestInfo.Session.User.IsModerator(category.Module.WorkingPrivileges, null, category.Organization);
			if (!gotRights)
				throw new AccessDeniedException();

			// rollback
			var oldParentID = category.ParentID;
			var oldAlias = category.Alias;
			var oldStatus = category.Status;
			category = await Category.RollbackAsync(requestInfo.GetParameter("x-version-id") ?? "", requestInfo.Session.User.ID, cancellationToken).ConfigureAwait(false);
			category.Set(true, true, oldAlias);

			// update cache & send notification
			Task.WhenAll
			(
				category.ClearRelatedCacheAsync(Utility.CancellationToken, requestInfo.CorrelationID),
				category.UpdateRelatedOnUpdatedAsync(requestInfo, oldParentID, Utility.CancellationToken),
				category.SendNotificationAsync("Update", category.ContentType.Notifications, oldStatus, category.Status, requestInfo, Utility.CancellationToken),
				category.Organization.SendRefreshingTasksAsync()
			).Execute();

			// send update messages
			var objectName = category.GetObjectName();
			var response = category.ToJson(true, false);
			new CommunicateMessage(requestInfo.ServiceName)
			{
				Type = $"{objectName}#Update",
				Data = response,
				ExcludedNodeID = Utility.NodeID
			}.Send();
			if (category.ParentCategory == null)
			{
				var versions = await category.FindVersionsAsync(requestInfo.IsCacheAvailable(), cancellationToken, false).ConfigureAwait(false);
				new UpdateMessage
				{
					Type = $"{requestInfo.ServiceName}#{objectName}#Update",
					Data = response.UpdateVersions(versions),
					DeviceID = "*"
				}.Send();
			}
			return response;
		}
	}
}