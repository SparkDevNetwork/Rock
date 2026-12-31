<%@ Page Language="C#" MasterPageFile="Site.Master" AutoEventWireup="true" Inherits="Rock.Web.UI.RockPage" %>
<%-- Copyright by the Spark Development Network; Licensed under the Rock Community License --%>

<asp:Content ID="ctMain" ContentPlaceHolderID="main" runat="server">
    <main class="chat-subpage">
        <%-- Kept apart from the zone, since Rock adds a wrapper beside that and cannot where code stands. --%>
        <asp:PlaceHolder ID="phHeading" runat="server">
            <% if ( Site.DefaultPageId.HasValue ) { %>
                <a class="chat-subpage-back" href="<%: Site.DefaultPageReference.BuildUrl() %>"><i class="ti ti-arrow-left" aria-hidden="true"></i>Back to chat</a>
            <% } %>
            <% if ( Rock.Web.Cache.PageCache.Get( PageId ).PageDisplayTitle ) { %>
                <h1 class="chat-subpage-title"><Rock:PageTitle ID="PageTitle" runat="server" /></h1>
            <% } %>
        </asp:PlaceHolder>
        <Rock:Zone Name="Main" runat="server" />
    </main>
</asp:Content>
